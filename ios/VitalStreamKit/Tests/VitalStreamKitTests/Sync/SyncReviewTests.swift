import Foundation
import Testing
@testable import VitalStreamKit

/// A cut-short run hands the next group its turn, a pause is bounded and "Sync now" ends it, and a re-scan's history
/// waits for Wi-Fi or charging. All samples are made up.
struct SyncReviewTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    private static let sleep = "HKCategoryTypeIdentifierSleepAnalysis"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private var state: SyncState? {
        fixture.states.state.withLock { $0 }
    }

    @Test func aRunCutShortResumesWithTheGroupWhoseTurnItWas() async throws {
        fixture.change { $0.keys.groups["sleep"] = .init() }
        let source = FakeHealthSource([
            Self.steps: (0..<3).map { _ in ([FakeHealthSource.sample(Self.steps)], []) },
            Self.sleep: [([FakeHealthSource.sample(Self.sleep)], [])],
            Self.heart: [([FakeHealthSource.sample()], [])],
        ])
        // The first upload (activity) is stored, then the run stops, as when background time runs out.
        let engine = fixture.engine(source, device: StopAfterFirstPost(server: fixture.server))
        #expect(await fixture.stop { _ = try await engine.run() } == .batchRefused(400))
        #expect(state?.nextGroup == "sleep")

        let before = fixture.server.batches.count
        _ = try await fixture.engine(source).run()
        let groups = fixture.server.batches.dropFirst(before).map(\.group)
        #expect(Array(groups.prefix(3)) == ["sleep", "vitals", "activity"])
    }

    @Test func groupsTurnInOrderAndAGoneGroupPassesItOn() {
        #expect(SyncEngine.rotated(["activity", "sleep", "vitals"], from: "sleep") == ["sleep", "vitals", "activity"])
        #expect(SyncEngine.rotated(["activity", "vitals"], from: "sleep") == ["vitals", "activity"])
        #expect(SyncEngine.rotated(["activity", "vitals"], from: "workouts") == ["activity", "vitals"])
        #expect(SyncEngine.successor(of: "vitals", in: ["activity", "vitals"]) == "activity")
    }

    @Test func aPauseLastsAtMostADayAndAHalf_AndSyncNowEndsIt() async throws {
        let source = FakeHealthSource([Self.heart: [([FakeHealthSource.sample()], [])]])
        fixture.change { $0.postFailures = [APIError.retryLater(after: 10 * 86400)] }
        let until = FakeSyncServer.now.addingTimeInterval(36 * 3600)
        #expect(await fixture.stop { _ = try await fixture.engine(source).run() } == .limitReached(until: until))

        fixture.engine(source).clearPause()
        #expect(state?.pausedUntil == nil)
        #expect(try await fixture.engine(source).run().uploaded == 1)
    }

    @Test func aRescansHistoryWaitsForWiFiOrPower_RecentDataDoesNot() async throws {
        let old = """
            {"deviceId":"\(fixture.record.deviceId.uuidString)","sourceSalt":"\(Data(repeating: 1, count: 32).base64EncodedString())"}
            """
        try fixture.states.save(try JSONDecoder().decode(SyncState.self, from: Data(old.utf8)))
        let recent = FakeHealthSource.sample()
        let history = FakeHealthSource.sample()
        let source = FakeHealthSource([Self.heart: [([history], [])]], recent: [Self.heart: [([recent], [])]])

        let stop = await fixture.stop { _ = try await fixture.engine(source, bulkAllowed: false).run() }
        #expect(stop == .waitingForWiFiOrPower)
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) } == [recent.uuid])

        _ = try await fixture.engine(source, bulkAllowed: true).run()
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) } == [recent.uuid, history.uuid])
        #expect(state?.rescanPending == false)
    }
}

extension SyncReviewTests {
    @Test func losingWiFiMidHistoryStopsTheRescanAtTheNextRound() async throws {
        let old = """
            {"deviceId":"\(fixture.record.deviceId.uuidString)","sourceSalt":"\(Data(repeating: 2, count: 32).base64EncodedString())"}
            """
        try fixture.states.save(try JSONDecoder().decode(SyncState.self, from: Data(old.utf8)))
        let pages = (0..<3).map { _ in [FakeHealthSource.sample()] }
        let source = FakeHealthSource([Self.heart: pages.map { ($0, []) }])
        // Wi-Fi for the first round of the history, then gone.
        let checks = Locked(0)
        let bulk: @Sendable () async -> Bool = {
            checks.withLock { count in
                count += 1
                return count == 1
            }
        }

        let stop = await fixture.stop { _ = try await fixture.engine(source, bulk: bulk).run() }

        #expect(stop == .waitingForWiFiOrPower)
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) } == [pages[0][0].uuid])
        #expect(fixture.states.state.withLock { $0?.historyAnchors[Self.heart] } == Data([1]))
    }
}

/// Stores the first POST, then refuses the next one for good (a status the uploader does not retry).
private struct StopAfterFirstPost: DeviceRequesting {
    let server: FakeSyncServer

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let answer = try await server.send(path, method: method, body: body)
        if method == "POST", server.posts.count > 1 {
            throw APIError.status(400)
        }
        return answer
    }
}
