import Foundation

/// One place the iPhone was, as sealed (the server sees none of it). Coordinates in degrees, rounded to 1e-5 (about a
/// metre) so the same fix always seals to the same bytes.
public struct LocationPayload: Equatable, Sendable, Codable {
    public enum Source: String, Sendable, Codable {
        case significantChange
        case visitArrival
        case visitDeparture
        case wifiChange
    }

    public let latitude: Double
    public let longitude: Double
    public let accuracyMeters: Double
    public let source: Source
    /// The exact time, in microseconds since the epoch; the server sees only the minute.
    public var timeMicros: Int64?

    public init(latitude: Double, longitude: Double, accuracyMeters: Double, source: Source, timeMicros: Int64? = nil) {
        self.timeMicros = timeMicros
        self.latitude = (latitude * 100_000).rounded() / 100_000
        self.longitude = (longitude * 100_000).rounded() / 100_000
        self.accuracyMeters = accuracyMeters.rounded()
        self.source = source
    }

    func at(_ micros: Int64) -> LocationPayload {
        var copy = self
        copy.timeMicros = micros
        return copy
    }
}
