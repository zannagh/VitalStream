import Foundation
import Testing
@testable import VitalStreamKit

/// A workout's whole route in the location history: its fixes at the Detailed track spacing as sealed track points,
/// ids from the route, deleted with it, recorded in one write and sent in pages. Positions are made up, near 0,0.
@Suite struct WorkoutRoutePointsTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("route-\(UUID().uuidString)")
    private let series = UUID()
    // Recent, as the log drops what is older than its retention.
    private let start = Date(timeIntervalSinceNow: -3600)

    private func log() -> FileContextEventLog {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return FileContextEventLog(url: directory.appendingPathComponent("events.json"))
    }

    /// A route of `count` fixes, one every `seconds`, moving north at `speed` m/s.
    private func fixes(_ count: Int, every seconds: Double = 1, speed: Double = 1.4) -> [[Double]] {
        (0..<count).map { index in
            let time = Double(index) * seconds
            return [time, 0.001 + time * speed / 111_320, 0.002, 12, 5, speed]
        }
    }

    private func makeReader(_ routes: FakeRoutes) throws -> (WorkoutMarkReader, WorkoutMarkStore) {
        let store = WorkoutMarkStore(defaults: try #require(UserDefaults(suiteName: "route-\(UUID().uuidString)")))
        store.since = start
        return (WorkoutMarkReader(routes: routes, state: store, now: { Date() }), store)
    }

    @Test func spacedFixesAreAllTrackPoints_SealedAtTheSameSize() throws {
        let rows = [[0.5, 0.00131, 0.00462, 12, 6.2, 1.44], [60, 0.0014, 0.0047, 12, 5], [61, 0.0014, 0.0047, 12, 5, -1], [1, 2]]

        let points = WorkoutRoutePoints.events(of: series, start: start, fixes: rows)

        #expect(points.count == 3)
        #expect(points.allSatisfy { $0.type == ContextEvent.trackType && $0.location?.source == .activity })
        #expect(points.map(\.time) == [start.addingTimeInterval(0.5), start.addingTimeInterval(60), start.addingTimeInterval(61)])
        #expect(points.map { $0.location?.speed } == [1.4, nil, nil])
        #expect(try points.map { try $0.sample.payload.encoded().count } == Array(repeating: ContextEvent.payloadSize, count: 3))
    }

    @Test func theIdsComeFromTheRouteAndThePlace_TheSameOnEverySync() {
        let first = WorkoutRoutePoints.events(of: series, start: start, fixes: fixes(3, every: 10)).map(\.id)
        let again = WorkoutRoutePoints.events(of: series, start: start, fixes: fixes(3, every: 10)).map(\.id)
        let other = WorkoutRoutePoints.events(of: UUID(), start: start, fixes: fixes(3, every: 10)).map(\.id)
        let marks = WorkoutMarks.events(of: series, start: start, fixes: fixes(3, every: 10)).map(\.id)

        #expect(first == again && Set(first).count == 3)
        #expect(Set(first).isDisjoint(with: other) && Set(first).isDisjoint(with: marks))
        #expect(!first.contains(series))
    }

    @Test func aReadRouteGivesItsMarksAndAllItsPoints_AndItsDeletionReachesEachOfThem() async throws {
        let route = UUID()
        let found = try makeReader(FakeRoutes(pages: [[route]], ends: [route: [.found(start: start, fixes: fixes(40))]]))

        let events = try await found.0.newMarks()

        #expect(events.filter { $0.type == ContextEvent.workoutType }.count == 2)
        #expect(events.filter { $0.type == ContextEvent.trackType }.count == 5)
        #expect(found.1.recorded == [RecordedRoute(route: route, indices: [0, 10, 20, 30, 39])])

        let deleting = WorkoutMarkReader(routes: FakeRoutes(pages: [[]], ends: [:], deleted: [route]), state: found.1, now: { Date() })
        let deletions = try await deleting.newMarks()

        #expect(Set(deletions.compactMap(\.deletes)) == Set(events.map(\.id)))
        #expect(deletions.filter { $0.type == ContextEvent.trackType }.count == 5)
        #expect(found.1.recorded.isEmpty)
    }

    @Test func aLongRouteIsRecordedInOneWrite_AndSentInPagesOfTheBatchLimit() async throws {
        let route = UUID()
        let (reader, _) = try makeReader(FakeRoutes(pages: [[route]], ends: [route: [.found(start: start, fixes: fixes(1_200, every: 10))]]))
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
        store.recorded = (0...WorkoutMarkStore.maxRecorded).map { RecordedRoute(route: UUID(), indices: [$0]) }

        #expect(store.recorded.count == WorkoutMarkStore.maxRecorded && store.recorded.first?.indices == [1])

        store.reset()
        #expect(store.recorded.isEmpty)
    }

    // MARK: thinning

    @Test func anHourAtOneFixASecond_IsThinnedToTheDetailedSpacing_KeepingBothEnds() {
        let route = fixes(3_600)

        let points = WorkoutRoutePoints.events(of: series, start: start, fixes: route)
        let kept = RouteThinning.kept(route)

        // A walk does 14 m in 10 s, under 15 m: one point every 10 s, and the last fix.
        #expect(points.count == 361)
        #expect(kept.first == 0 && kept.last == 3_599 && kept.dropLast().allSatisfy { $0 % 10 == 0 })
        #expect(points.map(\.time).first == start && points.map(\.time).last == start.addingTimeInterval(3_599))
        #expect(points.map(\.id) == kept.map { SeriesIDs.workoutRoutePoint(of: series, index: $0) })
    }

    @Test func aFastRideIsKeptByDistance_AsLiveTracksAre() {
        // 6 m/s: 15 m comes after 3 s, before 10 s.
        let kept = RouteThinning.kept(fixes(61, speed: 6))

        #expect(kept == Array(stride(from: 0, through: 60, by: 3)))
    }

    @Test func thinningMatchesTheLiveTracksRule_AndKeepsAShortRoute() {
        #expect(RouteThinning.spacing == TrackingSpacing(seconds: 10, meters: 15))
        #expect(RouteThinning.kept(fixes(2)) == [0, 1])
        #expect(RouteThinning.kept(fixes(1)) == [0])
        #expect(RouteThinning.kept([[1, 2]]).isEmpty)
    }
}
