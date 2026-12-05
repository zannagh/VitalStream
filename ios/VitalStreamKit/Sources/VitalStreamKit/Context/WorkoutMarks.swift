import Foundation

/// The two context events of a workout with a route: "started" at the route's first point and "ended" at its last,
/// each at the time HealthKit gave that fix. Location data like any other context event: recorded only while context
/// data is on, whether or not routes are synced.
public enum WorkoutMarks {
    /// The events of a route that started at `start`, from its fixes (`[seconds since start, latitude, longitude,
    /// altitude, horizontal accuracy]`, as `HealthKitSeriesReader` gives them); none without a fix.
    public static func events(of series: UUID, start: Date, fixes: [[Double]]) -> [ContextEvent] {
        guard let first = fixes.first, let last = fixes.last, first.count >= 5, last.count >= 5 else {
            return []
        }
        return [mark(first, of: series, start: start, end: false), mark(last, of: series, start: start, end: true)]
    }

    private static func mark(_ fix: [Double], of series: UUID, start: Date, end: Bool) -> ContextEvent {
        ContextEvent(
            id: SeriesIDs.workoutMark(of: series, end: end),
            time: start.addingTimeInterval(fix[0]),
            location: LocationPayload(
                latitude: fix[1], longitude: fix[2], accuracyMeters: fix[4], source: end ? .workoutEnd : .workoutStart))
    }
}
