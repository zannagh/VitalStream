import Foundation

/// Where `WorkoutMarkReader` keeps its place: since when routes count (the moment recording was seen on, so that
/// workouts from before are never marked), the HealthKit anchor, the routes to try again and which fixes of each
/// recorded route were kept. All go when context data is turned off.
public final class WorkoutMarkStore: @unchecked Sendable {
    private let defaults: UserDefaults
    private static let sinceKey = "workoutMarksSince"
    private static let anchorKey = "workoutMarksAnchor"
    private static let pendingKey = "workoutMarksPending"
    private static let recordedKey = "workoutMarksRecordedRoutes"
    /// Routes whose point count is kept for their deletion; older ones are long past the log's 21 days and the
    /// server's tombstones, and a deletion then still reaches their start and end.
    static let maxRecorded = 200

    public init(defaults: UserDefaults) {
        self.defaults = defaults
    }

    public var since: Date? {
        get { defaults.object(forKey: Self.sinceKey) as? Date }
        set { defaults.set(newValue, forKey: Self.sinceKey) }
    }

    public var anchor: Data? {
        get { defaults.data(forKey: Self.anchorKey) }
        set { defaults.set(newValue, forKey: Self.anchorKey) }
    }

    var pending: [PendingRoute] {
        get { defaults.data(forKey: Self.pendingKey).flatMap { try? JSONDecoder().decode([PendingRoute].self, from: $0) } ?? [] }
        set { defaults.set(try? JSONEncoder().encode(newValue), forKey: Self.pendingKey) }
    }

    /// The routes whose points were recorded, oldest first, at most `maxRecorded`.
    var recorded: [RecordedRoute] {
        get { defaults.data(forKey: Self.recordedKey).flatMap { try? JSONDecoder().decode([RecordedRoute].self, from: $0) } ?? [] }
        set { defaults.set(try? JSONEncoder().encode(Array(newValue.suffix(Self.maxRecorded))), forKey: Self.recordedKey) }
    }

    /// Forgets everything: marking starts anew, from the next time recording is on.
    public func reset() {
        defaults.removeObject(forKey: Self.sinceKey)
        defaults.removeObject(forKey: Self.anchorKey)
        defaults.removeObject(forKey: Self.pendingKey)
        defaults.removeObject(forKey: Self.recordedKey)
    }
}
