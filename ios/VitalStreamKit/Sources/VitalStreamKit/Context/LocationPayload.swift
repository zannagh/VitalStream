import Foundation

/// One place the iPhone was, as sealed (the server sees none of it). Coordinates in degrees, rounded to 1e-5 (about a
/// metre) so the same fix always seals to the same bytes.
public struct LocationPayload: Equatable, Sendable, Codable {
    public enum Source: String, Sendable, Codable {
        case significantChange
        case visitArrival
        case visitDeparture
        case wifiChange
        /// A point of an activity session.
        case activity
        /// The phone left the departure region.
        case regionExit
        /// The first point of a workout's route.
        case workoutStart
        /// The last point of a workout's route.
        case workoutEnd
    }

    public let latitude: Double
    public let longitude: Double
    public let accuracyMeters: Double
    public let source: Source
    /// The movement under way, for activity points.
    public let activityKind: ActivityKind?
    /// Speed in m/s, rounded to 0.1; nil when iOS did not know it.
    public let speed: Double?
    /// The exact time, in microseconds since the epoch; the server sees only the minute.
    public var timeMicros: Int64?

    public init(
        latitude: Double,
        longitude: Double,
        accuracyMeters: Double,
        source: Source,
        activityKind: ActivityKind? = nil,
        speed: Double? = nil,
        timeMicros: Int64? = nil
    ) {
        self.timeMicros = timeMicros
        self.latitude = (latitude * 100_000).rounded() / 100_000
        self.longitude = (longitude * 100_000).rounded() / 100_000
        self.accuracyMeters = accuracyMeters.rounded()
        self.source = source
        self.activityKind = activityKind
        self.speed = speed.flatMap { $0 >= 0 && $0.isFinite ? ($0 * 10).rounded() / 10 : nil }
    }

    /// Whether this is an arrival or a departure, which the server sees as its own type.
    public var isVisit: Bool {
        source == .visitArrival || source == .visitDeparture
    }

    /// Whether this marks a workout's start or end, which the server sees as its own type.
    public var isWorkoutMark: Bool {
        source == .workoutStart || source == .workoutEnd
    }

    func at(_ micros: Int64) -> LocationPayload {
        var copy = self
        copy.timeMicros = micros
        return copy
    }
}
