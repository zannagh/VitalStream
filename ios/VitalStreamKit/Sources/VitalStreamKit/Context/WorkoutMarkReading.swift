import Foundation

/// Gives the workout marks (`WorkoutMarks`) of the routes that came since it was last asked.
public protocol WorkoutMarkReading: Sendable {
    func newMarks() async throws -> [ContextEvent]
}
