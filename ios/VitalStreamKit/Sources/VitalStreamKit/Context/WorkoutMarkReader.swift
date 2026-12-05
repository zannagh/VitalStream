import Foundation

/// Turns new workout routes into their start and end marks (`WorkoutMarks`), and deleted ones into deletions of both.
/// It has an anchor of its own, apart from the routes' sync, so the marks come also while routes are not synced.
/// Routes that started before recording was seen on are never marked; the first call only notes that moment. The anchor
/// always moves on: a route whose ends Health gives short or not in time is tried again on the next calls, at most
/// `attempts` times in all, and then left out.
public struct WorkoutMarkReader: WorkoutMarkReading {
    static let attempts = 3
    static let retriesPerCall = 5
    /// Routes waiting for another try; past this many, the oldest are given up.
    static let maxPending = 50

    private let routes: any WorkoutRouteEnds
    private let state: WorkoutMarkStore
    private let now: @Sendable () -> Date

    public init(routes: any WorkoutRouteEnds, state: WorkoutMarkStore, now: @escaping @Sendable () -> Date = { Date() }) {
        self.routes = routes
        self.state = state
        self.now = now
    }

    public func newMarks() async throws -> [ContextEvent] {
        guard let since = state.since else {
            state.since = now()
            return []
        }
        var marks: [ContextEvent] = []
        var pending: [PendingRoute] = []
        for entry in state.pending.prefix(Self.retriesPerCall) {
            switch try await read(entry.route) {
            case .some(let found): marks += found
            case .none where entry.attempts + 1 < Self.attempts: pending.append(PendingRoute(route: entry.route, attempts: entry.attempts + 1))
            case .none: break
            }
        }
        pending += state.pending.dropFirst(Self.retriesPerCall)
        let page = try await routes.page(since: since, after: state.anchor)
        for route in page.added {
            if let found = try await read(route) {
                marks += found
            } else {
                pending.append(PendingRoute(route: route, attempts: 1))
            }
        }
        marks += page.deleted.flatMap { deleted in
            [false, true].map { ContextEvent(deleting: SeriesIDs.workoutMark(of: deleted, end: $0), of: ContextEvent.workoutType, time: now()) }
        }
        state.pending = Array(pending.filter { !page.deleted.contains($0.route) }.suffix(Self.maxPending))
        state.anchor = page.anchor
        return marks
    }

    // The route's marks; none for a route that is gone; nil when it should be tried again.
    private func read(_ route: UUID) async throws -> [ContextEvent]? {
        do {
            switch try await routes.ends(of: route) {
            case .found(let start, let first, let last): return WorkoutMarks.events(of: route, start: start, fixes: [first, last])
            case .gone: return []
            case .short: return nil
            }
        } catch SyncStop.healthTimedOut {
            return nil
        }
    }
}

/// A route whose ends are to be read again, and how often they were tried.
struct PendingRoute: Codable, Equatable, Sendable {
    let route: UUID
    let attempts: Int
}
