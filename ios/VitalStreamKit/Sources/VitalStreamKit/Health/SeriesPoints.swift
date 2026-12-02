import Foundation

/// Points as they are sealed: rounded, so a chunk is smaller and the same points always seal to the same bytes.
enum SeriesPoints {
    /// Times to the millisecond, coordinates to 1e-7 degrees (about a centimetre), metres to a tenth.
    static func rounded(_ points: [[Double]], kind: SeriesKind) -> [[Double]] {
        let places: [Double]
        switch kind {
        case .heartbeat: places = [1_000]
        case .route: places = [1_000, 10_000_000, 10_000_000, 10, 10]
        }
        return points.map { point in
            point.enumerated().map { index, value in
                guard index < places.count else {
                    return value
                }
                return (value * places[index]).rounded() / places[index]
            }
        }
    }
}
