import Foundation

/// Where `HealthKitWorkoutMarks` keeps its place: since when routes count (the moment recording was seen on, so that
/// workouts from before are never marked) and the HealthKit anchor. Both go when context data is turned off.
public final class WorkoutMarkStore: @unchecked Sendable {
    private let defaults: UserDefaults
    private static let sinceKey = "workoutMarksSince"
    private static let anchorKey = "workoutMarksAnchor"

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

    /// Forgets both: marking starts anew, from the next time recording is on.
    public func reset() {
        defaults.removeObject(forKey: Self.sinceKey)
        defaults.removeObject(forKey: Self.anchorKey)
    }
}
