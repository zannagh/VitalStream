import Foundation

/// A page of workout routes Health added or deleted, by HealthKit uuid, with the anchor after it.
public struct WorkoutRoutePage: Sendable {
    public let added: [UUID]
    public let deleted: [UUID]
    public let anchor: Data

    public init(added: [UUID], deleted: [UUID], anchor: Data) {
        self.added = added
        self.deleted = deleted
        self.anchor = anchor
    }
}

/// What a route's two ends read as.
public enum RouteEnds: Sendable, Equatable {
    /// The route started at `start`; its first and last fix as `[seconds since start, latitude, longitude, altitude,
    /// horizontal accuracy]`.
    case found(start: Date, first: [Double], last: [Double])
    /// Health has no fix near an end yet (a route still being written, or a store that answered early).
    case short
    /// The route is no longer in Health.
    case gone
}

/// Where the workout marks come from: new routes, and only the two ends of each, never a whole route.
public protocol WorkoutRouteEnds: Sendable {
    func page(since: Date, after anchor: Data?) async throws -> WorkoutRoutePage
    /// Throws `SyncStop.healthTimedOut` when Health does not answer in time.
    func ends(of route: UUID) async throws -> RouteEnds
}
