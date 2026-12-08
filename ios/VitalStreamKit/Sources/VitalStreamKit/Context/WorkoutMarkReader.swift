import Foundation

/// Turns new workout routes into their start and end marks (`WorkoutMarks`) and their points (`WorkoutRoutePoints`), and
/// deleted ones into deletions of all of them.
/// It has an anchor of its own, apart from the routes' sync, so the marks come also while routes are not synced.
/// Routes that started before recording was seen on are never marked; the first call only notes that moment. The anchor
/// always moves on: a route whose ends Health gives short or not in time is tried again on the next calls, at most
/// `attempts` times in all, and then left out. Routes come a page of ten at a time, so one call reads a few at most.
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
        var recorded = state.recorded
        for entry in state.pending.prefix(Self.retriesPerCall) {
            switch try await read(entry.route, into: &recorded) {
            case .some(let found): marks += found
            case .none where entry.attempts + 1 < Self.attempts: pending.append(PendingRoute(route: entry.route, attempts: entry.attempts + 1))
            case .none: break
            }
        }
        pending += state.pending.dropFirst(Self.retriesPerCall)
        let page = try await routes.page(since: since, after: state.anchor)
        for route in page.added {
            if let found = try await read(route, into: &recorded) {
                marks += found
            } else {
                pending.append(PendingRoute(route: route, attempts: 1))
            }
        }
        for deleted in page.deleted {
            marks += [false, true].map {
                ContextEvent(deleting: SeriesIDs.workoutMark(of: deleted, end: $0), of: ContextEvent.workoutType, time: now())
            }
            let indices = recorded.last { $0.route == deleted }?.indices ?? []
            marks += WorkoutRoutePoints.deletions(of: deleted, indices: indices, at: now())
            recorded.removeAll { $0.route == deleted }
        }
        state.recorded = recorded
        state.pending = Array(pending.filter { !page.deleted.contains($0.route) }.suffix(Self.maxPending))
        state.anchor = page.anchor
        return marks
    }

    // The route's marks and points, noted in `recorded`; none for a route that is gone; nil when it should be tried again.
    private func read(_ route: UUID, into recorded: inout [RecordedRoute]) async throws -> [ContextEvent]? {
        do {
            switch try await routes.ends(of: route) {
            case .found(let start, let fixes):
                let kept = RouteThinning.kept(fixes)
                let points = WorkoutRoutePoints.events(of: route, start: start, fixes: fixes, kept: kept)
                recorded.removeAll { $0.route == route }
                recorded.append(RecordedRoute(route: route, indices: kept))
                return WorkoutMarks.events(of: route, start: start, fixes: fixes) + points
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
