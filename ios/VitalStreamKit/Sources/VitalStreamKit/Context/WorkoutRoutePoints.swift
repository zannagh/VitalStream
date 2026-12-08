import Foundation

/// A workout route's fixes as track points of the location history: the owner chose whole routes, not only a workout's
/// start and end. Each is a `VitalStreamContextTrack` event (source `activity`, so the server and its pages take it as
/// any track point), sealed and padded like every context event; its id comes from the route and the fix's place in
/// it, so a resend is refused and a deleted route's points can be deleted.
public enum WorkoutRoutePoints {
    /// The points of a route that started at `start`, from its fixes (`RouteEnds.found`); a row too short is left out.
    public static func events(of series: UUID, start: Date, fixes: [[Double]]) -> [ContextEvent] {
        fixes.enumerated().compactMap { index, fix in
            guard fix.count >= 5 else {
                return nil
            }
            return ContextEvent(
                id: SeriesIDs.workoutRoutePoint(of: series, index: index),
                time: start.addingTimeInterval(fix[0]),
                location: LocationPayload(
                    latitude: fix[1], longitude: fix[2], accuracyMeters: fix[4], source: .activity,
                    speed: fix.count >= 6 ? fix[5] : nil))
        }
    }

    /// Deletions of a deleted route's `count` points.
    public static func deletions(of series: UUID, count: Int, at time: Date) -> [ContextEvent] {
        (0..<count).map {
            ContextEvent(deleting: SeriesIDs.workoutRoutePoint(of: series, index: $0), of: ContextEvent.trackType, time: time)
        }
    }
}
