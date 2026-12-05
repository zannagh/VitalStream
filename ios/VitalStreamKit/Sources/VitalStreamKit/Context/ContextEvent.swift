import Foundation

/// A location point or device event recorded on this iPhone, waiting to be sealed with the next sync.
public struct ContextEvent: Equatable, Sendable, Codable, Identifiable {
    /// Significant changes, region exits and Wi-Fi fixes.
    public static let locationType = "VitalStreamContextLocation"
    public static let visitType = "VitalStreamContextVisit"
    /// Points of an activity session.
    public static let trackType = "VitalStreamContextTrack"
    public static let wifiType = "VitalStreamContextWifi"
    public static let chargingType = "VitalStreamContextCharging"
    public static let types = [locationType, visitType, trackType, wifiType, chargingType]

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

    public init(id: UUID = UUID(), time: Date, sequence: Int64 = 0, location: LocationPayload? = nil, device: DeviceEventPayload? = nil) {
        self.id = id
        self.time = time
        self.sequence = sequence
        self.location = location
        self.device = device
    }

    public var type: String {
        switch (location, device?.event) {
        case let (location?, _) where location.isVisit: Self.visitType
        case let (location?, _) where location.source == .activity: Self.trackType
        case (.some, _): Self.locationType
        case (_, .chargingStarted?), (_, .chargingStopped?): Self.chargingType
        default: Self.wifiType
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
