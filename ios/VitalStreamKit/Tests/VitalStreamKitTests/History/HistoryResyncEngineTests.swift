import Foundation
import Testing
@testable import VitalStreamKit

/// A history re-sync counts a group as read in full only after a run that read its history to the end and left none of it
/// out: a refused group (context off), a paused context, a timed-out type, a deferred series or a type Health gave nothing
/// of never leads to an offer to delete.
struct HistoryResyncEngineTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let visit = "VitalStreamContextVisit"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    @Test func aCleanRunReadsTheGroupInFull_AndOffersOnlyWhatTheServerStillHolds() async throws {
        try resyncing(["vitals": 2])
        _ = try await fixture.engine(source([FakeHealthSource.sample(Self.heart)])).run()
        let progress = try #require(fixture.engine(source([])).historyResync())
        let vitals = try #require(progress.groups["vitals"])
        #expect(vitals.historyRead && vitals.read[Self.heart] == 1)
        #expect(HistoryOffer.decide(group(older: 2), keyEpoch: progress.keyEpoch, progress: progress) == .offer)
        #expect(HistoryOffer.decide(group(older: 3), keyEpoch: progress.keyEpoch, progress: progress) == .mismatch(server: 3, expected: 2))
    }

    @Test func aGroupTheServerRefused_IsNotReadInFull() async throws {
        try resyncing(["vitals": 2])
        fixture.change { $0.postFailures = [APIError.status(423)] }
        _ = await fixture.stop { _ = try await fixture.engine(source([FakeHealthSource.sample(Self.heart)])).run() }
        #expect(try state().resync["vitals"]?.historyRead == false)
    }

    @Test func aPausedContextGroup_IsNotReadInFull() async throws {
        fixture.change { $0.keys.groups["location"] = .init() }
        try resyncing(["vitals": 1, "location": 1]) { $0.contextPausedUntil = FakeSyncServer.now.addingTimeInterval(3600) }
        let source = FakeHealthSource([
            Self.heart: [([FakeHealthSource.sample(Self.heart)], [])], Self.visit: [([FakeHealthSource.sample(Self.visit)], [])],
        ])
        _ = await fixture.stop { _ = try await fixture.engine(source).run() }
        let resync = try state().resync
        #expect(resync["vitals"]?.historyRead == true)
        #expect(resync["location"]?.historyRead == false)
    }

    @Test func aTimedOutType_LeavesItsGroupUnread() async throws {
        try resyncing(["vitals": 2])
        let source = source([FakeHealthSource.sample(Self.heart)])
        source.silent.withLock { $0 = [Self.heart] }
        _ = await fixture.stop { _ = try await fixture.engine(source).run() }
        #expect(try state().resync["vitals"]?.historyRead == false)
    }

    @Test func aDeferredSeries_KeepsTheGroupReading() async throws {
        try resyncing(["vitals": 2])
        let source = source([FakeHealthSource.sample(Self.heart)])
        source.deferring.withLock { $0[Self.heart] = [UUID()] }
        _ = try await fixture.engine(source).run()
        let progress = try #require(fixture.engine(source).historyResync())
        #expect(progress.deferredTypes["vitals"] == [Self.heart])
        #expect(HistoryOffer.decide(group(older: 2), keyEpoch: progress.keyEpoch, progress: progress) == .stillReading)
    }

    @Test func aTypeHealthGaveNothingOf_IsNotOffered() async throws {
        try resyncing(["vitals": 2])
        _ = try await fixture.engine(source([])).run()
        let progress = try #require(fixture.engine(source([])).historyResync())
        #expect(progress.groups["vitals"]?.historyRead == true)
        #expect(HistoryOffer.decide(group(older: 2), keyEpoch: progress.keyEpoch, progress: progress) == .notRead(types: [Self.heart]))
    }

    private func source(_ samples: [HealthSample]) -> FakeHealthSource {
        FakeHealthSource([Self.heart: [(samples, [])]])
    }

    @Test func thisAppsOwnSamplesDoNotCount_AndReadsMustReachTheOldestOldRecord() async throws {
        try resyncing(["vitals": 2])
        let own = FakeHealthSource.sample(Self.heart)
        let engine = fixture.engine(source([own]), ownBundleId: "test.source")
        _ = try await engine.run()
        let progress = try #require(engine.historyResync())
        #expect(progress.groups["vitals"]?.read[Self.heart] == 0)
        #expect(HistoryOffer.decide(group(older: 2), keyEpoch: progress.keyEpoch, progress: progress) == .notRead(types: [Self.heart]))
        // Read from another source, but not as far back as the server's oldest old record.
        var later = progress.groups["vitals"]!
        (later.read[Self.heart], later.oldestRead[Self.heart]) = (1, 1_000_001)
        let reachedLater = HistoryResyncProgress(keyEpoch: progress.keyEpoch, groups: ["vitals": later], deferredTypes: [:])
        #expect(HistoryOffer.decide(group(older: 2, oldest: 1_000_000), keyEpoch: progress.keyEpoch, progress: reachedLater) == .notRead(types: [Self.heart]))
        #expect(HistoryOffer.decide(group(older: 2, oldest: 1_000_001), keyEpoch: progress.keyEpoch, progress: reachedLater) == .offer)
    }

    private func group(older: Int, oldest: Int64 = 1_000_001) -> PhoneHistoryStatus.Group {
        .init(group: "vitals", groupEpoch: 1, olderSamples: older, highWaterSeq: 9, olderTypes: [.init(type: Self.heart, oldestStartUs: oldest)])
    }

    // A state that began a re-sync at the manifest's key epoch with the server's counts, before the run.
    private func resyncing(_ baseline: [String: Int], _ change: (inout SyncState) -> Void = { _ in }) throws {
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.startHistoryResync(keyEpoch: fixture.server.state.withLock { $0.keys.keyEpoch }, now: FakeSyncServer.now, baseline: baseline)
        change(&state)
        try fixture.states.save(state)
    }

    private func state() throws -> SyncState {
        try #require(try fixture.states.load())
    }
}
