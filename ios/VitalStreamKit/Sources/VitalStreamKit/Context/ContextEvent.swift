import Foundation

/// A location point or device event recorded on this iPhone, waiting to be sealed with the next sync.
public struct ContextEvent: Equatable, Sendable, Codable, Identifiable {
    public static let locationType = "VitalStreamContextLocation"
    public static let wifiType = "VitalStreamContextWifi"
    public static let chargingType = "VitalStreamContextCharging"
    public static let types = [locationType, wifiType, chargingType]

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
        case (.some, _): Self.locationType
        case (_, .chargingStarted?), (_, .chargingStopped?): Self.chargingType
        default: Self.wifiType
        }
    }

    public var sample: HealthSample {
        let micros = HealthSample.micros(time)
        let payload = location != nil
            ? SamplePayload(kind: .location, location: location)
            : SamplePayload(kind: .deviceEvent, device: device)
        return HealthSample(uuid: id, type: type, startMicros: micros, endMicros: micros, payload: payload)
    }
}
