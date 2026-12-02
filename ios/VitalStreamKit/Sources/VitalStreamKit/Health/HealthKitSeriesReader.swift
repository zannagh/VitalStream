import HealthKit

/// Reads the points of a series sample: beats for a heartbeat series, location fixes for a workout route. Both are
/// `[seconds since the series start, …]` rows (see `SeriesChunk`).
struct HealthKitSeriesReader: Sendable {
    let store: HKHealthStore

    func points(of sample: HKSample) async throws -> [[Double]]? {
        switch sample {
        case let series as HKHeartbeatSeriesSample:
            var beats: [[Double]] = []
            for try await beat in HKHeartbeatSeriesQueryDescriptor(series).results(for: store) {
                beats.append([beat.timeIntervalSinceStart, beat.precededByGap ? 1 : 0])
                if beats.count >= Self.readLimit(.heartbeat) {
                    break
                }
            }
            return beats
        case let route as HKWorkoutRoute:
            var fixes: [[Double]] = []
            for try await location in HKWorkoutRouteQueryDescriptor(route).results(for: store) {
                let seconds = location.timestamp.timeIntervalSince(route.startDate)
                let row = [
                    seconds, location.coordinate.latitude, location.coordinate.longitude, location.altitude,
                    location.horizontalAccuracy,
                ]
                // A fix without a position carries a negative accuracy and meaningless coordinates.
                if location.horizontalAccuracy >= 0, row.allSatisfy(\.isFinite) {
                    fixes.append(row)
                }
                if fixes.count >= Self.readLimit(.route) {
                    break
                }
            }
            return fixes
        default:
            return nil
        }
    }

    /// One more than the cap, so a longer series is seen to be longer.
    private static func readLimit(_ kind: SeriesKind) -> Int {
        kind.pointsPerChunk * SeriesKind.maxChunks + 1
    }
}
