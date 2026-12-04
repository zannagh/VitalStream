import Foundation

/// The one circle to monitor: leaving it wakes the app.
public struct DepartureRegion: Equatable, Sendable {
    public static let radius: Double = 150

    public let latitude: Double
    public let longitude: Double
    public let radius: Double

    public init(around fix: LocationFix) {
        latitude = fix.latitude
        longitude = fix.longitude
        radius = Self.radius
    }
}
