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

    // MARK: reader

    private func makeReader(_ routes: FakeRoutes) throws -> (WorkoutMarkReader, WorkoutMarkStore) {
        let store = WorkoutMarkStore(defaults: try #require(UserDefaults(suiteName: "marks-\(UUID().uuidString)")))
        store.since = start
        return (WorkoutMarkReader(routes: routes, state: store, now: { Date() }), store)
    }

    @Test func aTimedOutAndAShortRoute_DoNotHoldUpAGoodOne_AndTheAnchorMovesOn() async throws {
        let (slow, short, good) = (UUID(), UUID(), UUID())
        let routes = FakeRoutes(pages: [[slow, short, good]], ends: [slow: [nil], short: [.short], good: [.found(start: start, first: fixes[0], last: fixes[2])]])
        let (reader, store) = try makeReader(routes)

        let marks = try await reader.newMarks()

        #expect(Set(marks.map(\.id)) == [SeriesIDs.workoutMark(of: good, end: false), SeriesIDs.workoutMark(of: good, end: true)])
        #expect(store.anchor == Data([1]))
        #expect(store.pending.map(\.route) == [slow, short])
    }

    @Test func aRouteIsTriedAtMostThreeTimes_AndOneThatComesRightIsMarkedLate() async throws {
        let (never, later) = (UUID(), UUID())
        let found = RouteEnds.found(start: start, first: fixes[0], last: fixes[2])
        let routes = FakeRoutes(pages: [[never, later], [], [], []], ends: [never: [.short, .short, .short, found], later: [.short, found]])
        let (reader, store) = try makeReader(routes)

        #expect(try await reader.newMarks().isEmpty)
        #expect(try await reader.newMarks().map(\.id).contains(SeriesIDs.workoutMark(of: later, end: true)))
        #expect(try await reader.newMarks().isEmpty)
        #expect(store.pending.isEmpty)
        #expect(try await reader.newMarks().isEmpty)
        #expect(routes.asked.withLock { $0 }.filter { $0 == never }.count == 3)
    }

    @Test func aDeletedRoute_DeletesBothItsEvents_AndTheyGoAsDeletionsWithTheSync() async throws {
        let gone = UUID()
        let routes = FakeRoutes(pages: [[]], ends: [:], deleted: [gone])
        let (reader, _) = try makeReader(routes)
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log(), isEnabled: { true }, marks: reader)

        let changes = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 10)

        #expect(changes.added.isEmpty)
        #expect(changes.deleted == [SeriesIDs.workoutMark(of: gone, end: false), SeriesIDs.workoutMark(of: gone, end: true)])
    }

    @Test func theFirstCallOnlyNotesWhenRecordingWasSeenOn() async throws {
        let store = WorkoutMarkStore(defaults: try #require(UserDefaults(suiteName: "marks-\(UUID().uuidString)")))
        let routes = FakeRoutes(pages: [[UUID()]], ends: [:])

        #expect(try await WorkoutMarkReader(routes: routes, state: store).newMarks().isEmpty)
        #expect(store.since != nil && routes.asked.withLock { $0 }.isEmpty)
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

/// Pages of new routes in turn, and for each route its ends in turn (nil: Health does not answer in time).
private final class FakeRoutes: WorkoutRouteEnds, @unchecked Sendable {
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
