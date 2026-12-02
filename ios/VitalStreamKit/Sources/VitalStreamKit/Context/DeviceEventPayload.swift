import Foundation

/// A device event as sealed. `network` is the Wi-Fi network's name when the owner allowed that on this iPhone, else a
/// stable hash keyed with a secret that never leaves the iPhone.
public struct DeviceEventPayload: Equatable, Sendable, Codable {
    public enum Event: String, Sendable, Codable {
        case wifiConnected
        case wifiDisconnected
        case chargingStarted
        case chargingStopped
    }

    public let event: Event
    public let network: String?
    /// Whether `network` is the network's name (true) or a hash (false).
    public let networkIsName: Bool?
    /// The exact time, in microseconds since the epoch; the server sees only the minute.
    public var timeMicros: Int64?

    public init(event: Event, network: String? = nil, networkIsName: Bool? = nil) {
        self.event = event
        self.network = network
        self.networkIsName = network == nil ? nil : networkIsName
    }

    func at(_ micros: Int64) -> DeviceEventPayload {
        var copy = self
        copy.timeMicros = micros
        return copy
    }
}
