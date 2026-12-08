import Foundation
@testable import VitalStreamKit

/// Gives its marks once, or fails when it has none.
final class FakeMarks: WorkoutMarkReading, @unchecked Sendable {
    let calls = Locked(0)
    private let marks: [ContextEvent]?

    init(_ marks: [ContextEvent]?) {
        self.marks = marks
    }

    func newMarks() async throws -> [ContextEvent] {
        calls.withLock { $0 += 1 }
        guard let marks else {
            throw SyncStop.healthTimedOut
        }
        return marks
    }
}
