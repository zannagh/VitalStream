import CoreLocation
import HealthKit
import os

/// New workout routes from Health, and of each only its first and last fix: each is asked for within `reach` of the
/// route's start or end, so a long route is never read whole.
public struct HealthKitRouteEnds: WorkoutRouteEnds {
    static let pageSize = 10
    static let reach: TimeInterval = 10 * 60

    private let store: HKHealthStore

    public init(store: HKHealthStore) {
        self.store = store
    }

    public func page(since: Date, after anchor: Data?) async throws -> WorkoutRoutePage {
        let page = try await AnchoredPage.read(
            HKSeriesType.workoutRoute(), predicate: NSPredicate(format: "%K >= %@", HKPredicateKeyPathStartDate, since as NSDate),
            after: anchor.flatMap(AnchorArchive.decode), limit: Self.pageSize, from: store)
        return WorkoutRoutePage(added: page.added.map(\.uuid), deleted: page.deleted.map(\.uuid), anchor: try AnchorArchive.encode(page.anchor))
    }

    public func ends(of uuid: UUID) async throws -> RouteEnds {
        let query = HKSampleQueryDescriptor(
            predicates: [.sample(type: HKSeriesType.workoutRoute(), predicate: HKQuery.predicateForObject(with: uuid))],
            sortDescriptors: [], limit: 1)
        let found = try await Deadline.run(within: HealthLimits.query, error: SyncStop.healthTimedOut) { [store] in
            try await query.result(for: store)
        }
        guard let route = found.first as? HKWorkoutRoute else {
            return .gone
        }
        let (start, end) = (route.startDate, route.endDate)
        let head = DateInterval(start: start, end: max(start, min(end, start.addingTimeInterval(Self.reach))))
        let tail = DateInterval(start: max(start, end.addingTimeInterval(-Self.reach)), end: end)
        guard let first = try await fixes(of: route, in: head).first, let last = try await fixes(of: route, in: tail).last else {
            return .short
        }
        return .found(start: start, first: Self.row(first, start: start), last: Self.row(last, start: start))
    }

    // The route's fixes with a position within `interval`, in time order.
    private func fixes(of route: HKWorkoutRoute, in interval: DateInterval) async throws -> [CLLocation] {
        try await Deadline.run(within: HealthLimits.series, error: SyncStop.healthTimedOut, start: { reply in
            let found = OSAllocatedUnfairLock<[CLLocation]>(initialState: [])
            let query = HKWorkoutRouteQuery(route: route, dateInterval: interval) { @Sendable _, locations, done, error in
                if let error {
                    reply.finish(.failure(error))
                    return
                }
                found.withLock { $0 += (locations ?? []).filter { $0.horizontalAccuracy >= 0 } }
                if done {
                    reply.finish(.success(found.withLock { $0 }.sorted { $0.timestamp < $1.timestamp }))
                }
            }
            store.execute(query)
            return { store.stop(query) }
        })
    }

    private static func row(_ fix: CLLocation, start: Date) -> [Double] {
        [fix.timestamp.timeIntervalSince(start), fix.coordinate.latitude, fix.coordinate.longitude, fix.altitude, fix.horizontalAccuracy]
    }
}
