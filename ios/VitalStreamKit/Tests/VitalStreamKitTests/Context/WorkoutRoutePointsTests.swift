import Foundation
import Testing
@testable import VitalStreamKit

/// A workout's whole route in the location history: every fix a sealed track point, ids from the route, deleted with
/// it, recorded in one write and sent in pages. Positions are made up, near 0,0.
@Suite struct WorkoutRoutePointsTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("route-\(UUID().uuidString)")
    private let series = UUID()
    // Recent, as the log drops what is older than its retention.
    private let start = Date(timeIntervalSinceNow: -3600)

    private func log() -> FileContextEventLog {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return FileContextEventLog(url: directory.appendingPathComponent("events.json"))
    }

    /// A route of `count` fixes, one a second.
    private func fixes(_ count: Int) -> [[Double]] {
        (0..<count).map { [Double($0), 0.001 + Double($0) * 0.00001, 0.002, 12, 5, 1.44] }
    }

    private func makeReader(_ routes: FakeRoutes) throws -> (WorkoutMarkReader, WorkoutMarkStore) {
        let store = WorkoutMarkStore(defaults: try #require(UserDefaults(suiteName: "route-\(UUID().uuidString)")))
        store.since = start
        return (WorkoutMarkReader(routes: routes, state: store, now: { Date() }), store)
    }

    @Test func everyFixIsATrackPoint_SealedAtTheSameSize() throws {
        let rows = [[0.5, 0.00131, 0.00462, 12, 6.2, 1.44], [60, 0.0014, 0.0047, 12, 5], [61, 0.0014, 0.0047, 12, 5, -1], [1, 2]]

        let points = WorkoutRoutePoints.events(of: series, start: start, fixes: rows)

        #expect(points.count == 3)
        #expect(points.allSatisfy { $0.type == ContextEvent.trackType && $0.location?.source == .activity })
        #expect(points.map(\.time) == [start.addingTimeInterval(0.5), start.addingTimeInterval(60), start.addingTimeInterval(61)])
        #expect(points.map { $0.location?.speed } == [1.4, nil, nil])
        #expect(try points.map { try $0.sample.payload.encoded().count } == Array(repeating: ContextEvent.payloadSize, count: 3))
    }

    @Test func theIdsComeFromTheRouteAndThePlace_TheSameOnEverySync() {
        let first = WorkoutRoutePoints.events(of: series, start: start, fixes: fixes(3)).map(\.id)
        let again = WorkoutRoutePoints.events(of: series, start: start, fixes: fixes(3)).map(\.id)
        let other = WorkoutRoutePoints.events(of: UUID(), start: start, fixes: fixes(3)).map(\.id)
        let marks = WorkoutMarks.events(of: series, start: start, fixes: fixes(3)).map(\.id)

        #expect(first == again && Set(first).count == 3)
        #expect(Set(first).isDisjoint(with: other) && Set(first).isDisjoint(with: marks))
        #expect(!first.contains(series))
    }

    @Test func aReadRouteGivesItsMarksAndAllItsPoints_AndItsDeletionReachesEachOfThem() async throws {
        let route = UUID()
        let found = try makeReader(FakeRoutes(pages: [[route]], ends: [route: [.found(start: start, fixes: fixes(40))]]))

        let events = try await found.0.newMarks()

        #expect(events.filter { $0.type == ContextEvent.workoutType }.count == 2)
        #expect(events.filter { $0.type == ContextEvent.trackType }.count == 40)
        #expect(found.1.recorded == [RecordedRoute(route: route, points: 40)])

        let deleting = WorkoutMarkReader(routes: FakeRoutes(pages: [[]], ends: [:], deleted: [route]), state: found.1, now: { Date() })
        let deletions = try await deleting.newMarks()

        #expect(Set(deletions.compactMap(\.deletes)) == Set(events.map(\.id)))
        #expect(deletions.filter { $0.type == ContextEvent.trackType }.count == 40)
        #expect(found.1.recorded.isEmpty)
    }

    @Test func aLongRouteIsRecordedInOneWrite_AndSentInPagesOfTheBatchLimit() async throws {
        let route = UUID()
        let (reader, _) = try makeReader(FakeRoutes(pages: [[route]], ends: [route: [.found(start: start, fixes: fixes(1_200))]]))
        let log = log()
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { true }, marks: reader)

        _ = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 1_000)
        let page = try await source.changes(of: ContextEvent.trackType, in: .startingFrom(.distantPast), after: nil, limit: 1_000)

        #expect(page.added.count == ContextChangeSource.pageSize)
        let reopened = FileContextEventLog(url: directory.appendingPathComponent("events.json"))
        let kept = reopened.events(of: ContextEvent.trackType, after: 0, limit: 2_000)
        #expect(kept.count == 1_200)
        #expect(kept.map(\.sequence) == Array(Int64(3)...Int64(1_202)))
    }

    @Test func whileRecordingIsOff_NoPointIsRecorded() async throws {
        let route = UUID()
        let (reader, _) = try makeReader(FakeRoutes(pages: [[route]], ends: [route: [.found(start: start, fixes: fixes(300))]]))
        let log = log()
        let source = ContextChangeSource(base: FakeHealthSource([:]), log: log, isEnabled: { false }, marks: reader)

        _ = try await source.changes(of: ContextEvent.workoutType, in: .startingFrom(.distantPast), after: nil, limit: 10)

        #expect(log.events(of: ContextEvent.trackType, after: 0, limit: 10).isEmpty)
    }

    @Test func theStoreKeepsTheLatestRoutes_AndForgetsThemOnReset() throws {
        let store = WorkoutMarkStore(defaults: try #require(UserDefaults(suiteName: "route-\(UUID().uuidString)")))
        store.recorded = (0...WorkoutMarkStore.maxRecorded).map { RecordedRoute(route: UUID(), points: $0) }

        #expect(store.recorded.count == WorkoutMarkStore.maxRecorded && store.recorded.first?.points == 1)

        store.reset()
        #expect(store.recorded.isEmpty)
    }
}
