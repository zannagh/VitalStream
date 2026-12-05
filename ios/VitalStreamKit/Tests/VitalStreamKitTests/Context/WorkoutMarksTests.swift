import Foundation
import Testing
@testable import VitalStreamKit

/// A workout's start and end as context events: what they hold, and that only recording lets them in. Positions are
/// made up, near 0,0.
@Suite struct WorkoutMarksTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("marks-\(UUID().uuidString)")
    private let series = UUID()
    // Recent, as the log drops what is older than its retention.
    private let start = Date(timeIntervalSinceNow: -3600)

    private func log() -> FileContextEventLog {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return FileContextEventLog(url: directory.appendingPathComponent("events.json"))
    }

    private var fixes: [[Double]] {
        [[0.5, 0.00131, 0.00462, 12, 6.2], [60, 0.0014, 0.0047, 12, 5], [1800, 0.00141, 0.00472, 13, 4.4]]
    }

    @Test func aRoutesFirstAndLastFix_AreItsStartAndEnd_UnderTheWorkoutType_AtTheFixesTimes() throws {
        let marks = WorkoutMarks.events(of: series, start: start, fixes: fixes)

        #expect(marks.map(\.location?.source) == [.workoutStart, .workoutEnd])
        #expect(marks.allSatisfy { $0.type == ContextEvent.workoutType })
        #expect(marks.map(\.time) == [start.addingTimeInterval(0.5), start.addingTimeInterval(1800)])
        #expect(marks[1].location?.latitude == 0.00141 && marks[1].location?.accuracyMeters == 4)
        #expect(try marks.map { try $0.sample.payload.encoded().count } == [ContextEvent.payloadSize, ContextEvent.payloadSize])
        #expect(WorkoutMarks.events(of: series, start: start, fixes: []).isEmpty)
    }

    @Test func theIdsComeFromTheRoute_TheSameOnEverySync_AndTellNothingOfIt() {
        let first = WorkoutMarks.events(of: series, start: start, fixes: fixes).map(\.id)
        let again = WorkoutMarks.events(of: series, start: start, fixes: Array(fixes.prefix(2))).map(\.id)
        let other = WorkoutMarks.events(of: UUID(), start: start, fixes: fixes).map(\.id)

        #expect(first == again)
        #expect(Set(first).isDisjoint(with: other))
        #expect(!first.contains(series) && !first.contains(SeriesIDs.summary(of: series)))
    }

    @Test func marksAreRecordedWhenTheirTypeSyncs_OnlyWhileRecording() async throws {
        let log = log()
        let enabled = Locked(true)
        let reader = FakeMarks(WorkoutMarks.events(of: series, start: start, fixes: fixes))
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { enabled.withLock { $0 } }, marks: reader)

        let changes = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 10)
        #expect(changes.added.map(\.type) == [ContextEvent.workoutType, ContextEvent.workoutType])

        enabled.withLock { $0 = false }
        log.wipe()
        _ = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 10)
        #expect(log.events(of: ContextEvent.workoutType, after: 0, limit: 10).isEmpty)
        #expect(reader.calls.withLock { $0 } == 1)
    }

    @Test func aFailedReadLeavesTheMarksForLater_AndTheSyncGoesOn() async throws {
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log(), isEnabled: { true }, marks: FakeMarks(nil))

        let changes = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 10)

        #expect(changes.isEmpty)
    }

    @Test func theStoreForgetsItsPlace() throws {
        let defaults = try #require(UserDefaults(suiteName: "marks-\(UUID().uuidString)"))
        let store = WorkoutMarkStore(defaults: defaults)
        store.since = start
        store.anchor = Data([1, 2])

        store.reset()

        #expect(store.since == nil && store.anchor == nil)
    }
}

/// Gives its marks once, or fails when it has none.
private final class FakeMarks: WorkoutMarkReading, @unchecked Sendable {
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
