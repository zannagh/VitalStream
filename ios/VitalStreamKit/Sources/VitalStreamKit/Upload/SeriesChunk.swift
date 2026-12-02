import Foundation

/// A slice of one series' points. A heartbeat is `[seconds since the series start, 1 if a gap precedes it else 0]`; a
/// route fix is `[seconds since the start, latitude, longitude, altitude in metres, horizontal accuracy in metres]`.
public struct SeriesChunk: Equatable, Sendable, Codable {
    /// The uuid of the series sample this slice belongs to.
    public var series: UUID
    public var index: Int
    public var points: [[Double]]

    public init(series: UUID, index: Int, points: [[Double]]) {
        self.series = series
        self.index = index
        self.points = points
    }
}
