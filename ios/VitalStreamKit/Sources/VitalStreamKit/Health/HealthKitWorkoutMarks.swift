import HealthKit

/// Reads the workout routes HealthKit added since the last call, for their start and end marks only. It has an anchor
/// of its own, apart from the routes' sync, so the marks come also while routes are not synced. Routes that started
/// before recording was seen on are never marked; the first call only notes that moment.
public struct HealthKitWorkoutMarks: WorkoutMarkReading {
    static let pageSize = 10

    private let store: HKHealthStore
    private let state: WorkoutMarkStore
    private let now: @Sendable () -> Date

    public init(store: HKHealthStore, state: WorkoutMarkStore, now: @escaping @Sendable () -> Date = { Date() }) {
        self.store = store
        self.state = state
        self.now = now
    }

    /// The marks of up to a page of new routes. A route Health still gives short is read again next time: the page's
    /// anchor is kept only when every route of it was read in full.
    public func newMarks() async throws -> [ContextEvent] {
        guard let since = state.since else {
            state.since = now()
            return []
        }
        let page = try await AnchoredPage.read(
            HKSeriesType.workoutRoute(), predicate: NSPredicate(format: "%K >= %@", HKPredicateKeyPathStartDate, since as NSDate),
            after: state.anchor.flatMap(AnchorArchive.decode), limit: Self.pageSize, from: store)
        let reader = HealthKitSeriesReader(store: store)
        var marks: [ContextEvent] = []
        for case let route as HKWorkoutRoute in page.added {
            do {
                let fixes = try await SeriesLoader.load(count: route.count, cap: SeriesKind.cap(.route)) {
                    try await Deadline.run(within: HealthLimits.series, error: SyncStop.healthTimedOut) { try await reader.read(route) }
                }
                marks += WorkoutMarks.events(of: route.uuid, start: route.startDate, fixes: fixes)
            } catch SyncStop.healthIncomplete {
                return []
            }
        }
        state.anchor = try AnchorArchive.encode(page.anchor)
        return marks
    }
}
