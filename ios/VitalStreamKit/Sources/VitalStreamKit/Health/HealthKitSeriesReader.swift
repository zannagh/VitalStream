import HealthKit

/// Reads the points of a series sample: beats for a heartbeat series, location fixes for a workout route. Both are
/// `[seconds since the series start, …]` rows (see `SeriesChunk`). A fix without a position is left out of `points` but
/// counted as delivered.
struct HealthKitSeriesReader: Sendable {
    let store: HKHealthStore

    func read(_ sample: HKSample) async throws -> SeriesLoader.Read {
        switch sample {
        case let series as HKHeartbeatSeriesSample:
            var beats: [[Double]] = []
            for try await beat in HKHeartbeatSeriesQueryDescriptor(series).results(for: store) {
                beats.append([beat.timeIntervalSinceStart, beat.precededByGap ? 1 : 0])
                if beats.count >= Self.readLimit(.heartbeat) {
                    break
                }
            }
            return SeriesLoader.Read(points: beats, delivered: beats.count)
        case let route as HKWorkoutRoute:
            var fixes: [[Double]] = []
            var delivered = 0
            for try await location in HKWorkoutRouteQueryDescriptor(route).results(for: store) {
                delivered += 1
                let seconds = location.timestamp.timeIntervalSince(route.startDate)
                let row = [
                    seconds, location.coordinate.latitude, location.coordinate.longitude, location.altitude,
                    location.horizontalAccuracy,
                ]
                // A fix without a position carries a negative accuracy and meaningless coordinates.
                if location.horizontalAccuracy >= 0, row.allSatisfy(\.isFinite) {
                    fixes.append(row)
                }
                if delivered >= Self.readLimit(.route) {
                    break
                }
            }
            return SeriesLoader.Read(points: fixes, delivered: delivered)
        default:
            return SeriesLoader.Read(points: [], delivered: 0)
        }
    }

    /// The cap: reading stops there, since more is not sent.
    private static func readLimit(_ kind: SeriesKind) -> Int {
        SeriesKind.cap(kind)
    }
}
