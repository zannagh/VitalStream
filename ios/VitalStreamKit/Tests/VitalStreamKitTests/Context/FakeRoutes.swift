import Foundation
@testable import VitalStreamKit

/// Pages of new routes in turn, and for each route its ends in turn (nil: Health does not answer in time).
final class FakeRoutes: WorkoutRouteEnds, @unchecked Sendable {
    let asked = Locked<[UUID]>([])
    private let pages: Locked<[[UUID]]>
    private let ends: Locked<[UUID: [RouteEnds?]]>
    private let deleted: [UUID]

    init(pages: [[UUID]], ends: [UUID: [RouteEnds?]], deleted: [UUID] = []) {
        self.pages = Locked(pages)
        self.ends = Locked(ends)
        self.deleted = deleted
    }

    func page(since: Date, after anchor: Data?) async throws -> WorkoutRoutePage {
        let added = pages.withLock { $0.isEmpty ? [] : $0.removeFirst() }
        return WorkoutRoutePage(added: added, deleted: deleted, anchor: Data([1]))
    }

    func ends(of route: UUID) async throws -> RouteEnds {
        asked.withLock { $0.append(route) }
        let next = ends.withLock { $0[route]?.isEmpty == false ? $0[route]!.removeFirst() : RouteEnds?.some(.gone) }
        guard let next else {
            throw SyncStop.healthTimedOut
        }
        return next
    }
}
