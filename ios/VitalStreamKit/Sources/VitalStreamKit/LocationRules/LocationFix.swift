import Foundation

/// A location the app received. `speed` is in m/s and negative when iOS did not know it; `accuracy` is the
/// horizontal accuracy in meters.
public struct LocationFix: Codable, Equatable, Sendable {
    public let latitude: Double
    public let longitude: Double
    public let accuracy: Double
    public let speed: Double

    public init(latitude: Double, longitude: Double, accuracy: Double = 5, speed: Double = -1) {
        self.latitude = latitude
        self.longitude = longitude
        self.accuracy = accuracy
        self.speed = speed
    }

    /// Meters to `other`; a flat-earth approximation, close enough for points a few kilometers apart.
    public func distance(to other: LocationFix) -> Double {
        let metersPerDegree = 111_320.0
        let meanLatitude = (latitude + other.latitude) / 2 * .pi / 180
        let east = (other.longitude - longitude) * metersPerDegree * cos(meanLatitude)
        let north = (other.latitude - latitude) * metersPerDegree
        return (east * east + north * north).squareRoot()
    }
}
