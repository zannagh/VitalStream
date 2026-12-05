import Foundation

/// A location point or device event recorded on this iPhone, waiting to be sealed with the next sync.
public struct ContextEvent: Equatable, Sendable, Codable, Identifiable {
    /// Significant changes, region exits and Wi-Fi fixes.
    public static let locationType = "VitalStreamContextLocation"
    public static let visitType = "VitalStreamContextVisit"
    /// Points of an activity session.
    public static let trackType = "VitalStreamContextTrack"
    /// A workout's start and end, at the first and last point of its route (`WorkoutMarks`).
    public static let workoutType = "VitalStreamContextWorkout"
    public static let wifiType = "VitalStreamContextWifi"
    public static let chargingType = "VitalStreamContextCharging"
    public static let types = [locationType, visitType, trackType, workoutType, wifiType, chargingType]

    public static func isContextType(_ type: String) -> Bool {
        types.contains(type)
    }

    /// Also the sample's uuid, so a resend is refused instead of stored twice.
    public let id: UUID
    public let time: Date
    /// Order of recording; the sync's anchor.
    public var sequence: Int64
    public let location: LocationPayload?
    public let device: DeviceEventPayload?
    /// The type the event was recorded with. It never changes, so an event the server may already hold under its type
    /// is never sent again under another one.
    public let type: String
    /// The event this one deletes on the server (a workout mark whose workout went from Health); it has no payload.
    /// Waiting in the log, a deletion is dropped like any event once the server acknowledged it.
    public let deletes: UUID?

    public init(id: UUID = UUID(), time: Date, sequence: Int64 = 0, location: LocationPayload? = nil, device: DeviceEventPayload? = nil) {
        self.id = id
        self.time = time
        self.sequence = sequence
        self.location = location
        self.device = device
        type = Self.type(location: location, device: device, visits: true)
        deletes = nil
    }

    /// A deletion of the event `deleted` of `type`, recorded at `time`.
    public init(deleting deleted: UUID, of type: String, time: Date) {
        id = UUID()
        self.time = time
        sequence = 0
        location = nil
        device = nil
        self.type = type
        deletes = deleted
    }

    /// An event stored by an app from before the visit and track types has no type; it keeps the one it had then.
    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        id = try values.decode(UUID.self, forKey: .id)
        time = try values.decode(Date.self, forKey: .time)
        sequence = try values.decode(Int64.self, forKey: .sequence)
        location = try values.decodeIfPresent(LocationPayload.self, forKey: .location)
        device = try values.decodeIfPresent(DeviceEventPayload.self, forKey: .device)
        type = try values.decodeIfPresent(String.self, forKey: .type)
            ?? Self.type(location: location, device: device, visits: false)
        deletes = try values.decodeIfPresent(UUID.self, forKey: .deletes)
    }

    private static func type(location: LocationPayload?, device: DeviceEventPayload?, visits: Bool) -> String {
        switch (location, device?.event) {
        case let (location?, _) where visits && location.isVisit: visitType
        case let (location?, _) where visits && location.isWorkoutMark: workoutType
        case let (location?, _) where visits && location.source == .activity: trackType
        case (.some, _): locationType
        case (_, .chargingStarted?), (_, .chargingStopped?): chargingType
        default: wifiType
        }
    }

    /// Every sealed context event is this many bytes before sealing, so size says nothing about what happened.
    static let payloadSize = 448

    /// The plaintext times the server sees are rounded down to the minute; the exact time is inside the sealed record.
    static let envelopeStep: Int64 = 60 * 1_000_000

    public var sample: HealthSample {
        let exact = HealthSample.micros(time)
        var payload = location != nil
            ? SamplePayload(kind: .location, location: location?.at(exact))
            : SamplePayload(kind: .deviceEvent, device: device?.at(exact))
        SeriesPadding.fill(&payload, to: Self.payloadSize)
        let rounded = exact - (exact % Self.envelopeStep + Self.envelopeStep) % Self.envelopeStep
        return HealthSample(uuid: id, type: type, startMicros: rounded, endMicros: rounded, payload: payload)
    }
}
