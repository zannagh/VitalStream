import Foundation

/// Where `WorkoutMarkReader` keeps its place: since when routes count (the moment recording was seen on, so that
/// workouts from before are never marked), the HealthKit anchor and the routes to try again. All go when context data
/// is turned off.
public final class WorkoutMarkStore: @unchecked Sendable {
    private let defaults: UserDefaults
    private static let sinceKey = "workoutMarksSince"
    private static let anchorKey = "workoutMarksAnchor"
    private static let pendingKey = "workoutMarksPending"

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

    /// Forgets everything: marking starts anew, from the next time recording is on.
    public func reset() {
        defaults.removeObject(forKey: Self.sinceKey)
        defaults.removeObject(forKey: Self.anchorKey)
        defaults.removeObject(forKey: Self.pendingKey)
    }
}
