import Foundation

/// A workout route's fixes as track points of the location history: the owner chose whole routes, not only a workout's
/// start and end, thinned to the Detailed preset's track spacing (`RouteThinning`). Each is a `VitalStreamContextTrack` event (source `activity`, so the server and its pages take it as
/// any track point), sealed and padded like every context event; its id comes from the route and the fix's place in
/// it (its index among all the route's fixes), so a resend is refused and a deleted route's points can be deleted.
public enum WorkoutRoutePoints {
    /// The points of a route that started at `start`, from its fixes (`RouteEnds.found`): the kept ones, by their index.
    public static func events(of series: UUID, start: Date, fixes: [[Double]]) -> [ContextEvent] {
        events(of: series, start: start, fixes: fixes, kept: RouteThinning.kept(fixes))
    }

    static func events(of series: UUID, start: Date, fixes: [[Double]], kept: [Int]) -> [ContextEvent] {
        kept.map { index in
            let fix = fixes[index]
            return ContextEvent(
                id: SeriesIDs.workoutRoutePoint(of: series, index: index),
                time: start.addingTimeInterval(fix[0]),
                location: LocationPayload(
                    latitude: fix[1], longitude: fix[2], accuracyMeters: fix[4], source: .activity,
                    speed: fix.count >= 6 ? fix[5] : nil))
        }
    }

    /// Deletions of a deleted route's points, by the indices that were kept.
    public static func deletions(of series: UUID, indices: [Int], at time: Date) -> [ContextEvent] {
        indices.map {
            ContextEvent(deleting: SeriesIDs.workoutRoutePoint(of: series, index: $0), of: ContextEvent.trackType, time: time)
        }
    }
}
