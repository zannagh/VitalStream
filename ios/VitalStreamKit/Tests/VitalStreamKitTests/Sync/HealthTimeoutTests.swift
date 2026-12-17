import Foundation
import Testing
@testable import VitalStreamKit

/// Health not answering for some types, and a run that was given up on.
struct HealthTimeoutTests {
    private static let heartRate = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"

    @Test func aTypeThatTimesOutHoldsUpNoOther() async throws {
        let fixture = try SyncFixture()
        let source = FakeHealthSource([
            Self.heartRate: [([FakeHealthSource.sample(Self.heartRate)], [])],
            Self.steps: [([FakeHealthSource.sample(Self.steps)], [])],
        ])
        source.fail(Self.heartRate, with: .healthTimedOut)
        let engine = fixture.engine(source)
        #expect(await fixture.stop { _ = try await engine.run() } == .healthTimedOut)
        #expect(fixture.server.batches.flatMap(\.samples).count == 1)
        // Asked once, not again in the history pass.
        #expect(source.queries.filter { $0.hasPrefix(Self.heartRate) }.count == 1)
        let state = try #require(try fixture.states.load())
        #expect(state.lastCompleted == nil)
        #expect(state.historyAnchors[Self.heartRate] == nil)
        #expect(state.historyAnchors[Self.steps] != nil)
    }

    @Test func aRunThatWasGivenUpOnNeitherSavesNorSends() async throws {
        let fixture = try SyncFixture()
        let source = FakeHealthSource([Self.heartRate: [([FakeHealthSource.sample(Self.heartRate)], [])]])
        let engine = fixture.engine(source)
        let record = try engine.pairing()
        let manifest = try await engine.syncKeys(for: record).manifest
        let old = SyncRun(
            record: record, manifest: manifest, state: SyncState(deviceId: record.deviceId, now: FakeSyncServer.now),
            lease: engine.lease.begin(), pauseClears: 0)
        _ = try await engine.run()
        let saved = try fixture.states.load()
        #expect(throws: CancellationError.self) { try engine.save(old) }
        #expect(throws: CancellationError.self) { try engine.requireSamePairing(old) }
        #expect(try fixture.states.load() == saved)
    }

    /// Three types of the vitals group never answer. What the fourth gave is sent, and the next sync starts elsewhere.
    @Test func aSilentGroupIsSentAsFarAsReadAndLosesItsTurn() async throws {
        let silent = ["HKQuantityTypeIdentifierOxygenSaturation", "HKQuantityTypeIdentifierRespiratoryRate",
                      "HKQuantityTypeIdentifierRestingHeartRate"]
        let fixture = try SyncFixture()
        var pages = [Self.heartRate: [(added: [FakeHealthSource.sample(Self.heartRate)], deleted: [UUID]())]]
        pages[Self.steps] = [(added: [FakeHealthSource.sample(Self.steps)], deleted: [])]
        silent.forEach { pages[$0] = [] }
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.nextGroup = "vitals"
        try fixture.states.save(state)
        let source = FakeHealthSource([:], recent: pages)
        silent.forEach { source.fail($0, with: .healthTimedOut) }
        let engine = fixture.engine(source)

        #expect(await fixture.stop { _ = try await engine.run() } == .healthTimedOut)
        #expect(fixture.server.batches.map(\.group) == ["vitals"])
        state = try #require(try fixture.states.load())
        #expect(state.recentAnchors[Self.heartRate] == Data([1]))
        #expect(state.recentAnchors[silent[0]] == nil)
        #expect(state.nextGroup == "activity" && state.lastCompleted == nil)

        #expect(await fixture.stop { _ = try await engine.run() } == .healthTimedOut)
        #expect(fixture.server.batches.map(\.group) == ["vitals", "activity"])
    }

    /// The rest of a new type's history must not go over mobile data because its first page got no answers.
    @Test func aPageWithoutAnyAnswerIsNotTheEndOfTheHistory() async throws {
        let heartbeat = "HKDataTypeIdentifierHeartbeatSeries"
        let series = UUID()
        let fixture = try SyncFixture()
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.knownTypes = [Self.steps]
        state.rescanPending = true
        try fixture.states.save(state)
        let source = FakeHealthSource([
            heartbeat: [([], []), ([FakeHealthSource.sample(heartbeat)], [])],
            Self.steps: [([FakeHealthSource.sample(Self.steps)], [])],
        ])
        source.deferring.withLock { $0[heartbeat] = [series] }
        source.silent.withLock { $0 = [heartbeat] }

        #expect(await fixture.stop { _ = try await fixture.engine(source).run() } == .healthTimedOut)
        state = try #require(try fixture.states.load())
        #expect(state.historyAnchors[heartbeat] == Data([1]))
        #expect(state.deferredSeries.map(\.uuid) == [series])
        #expect(state.newTypes == [heartbeat] && state.rescanPending && state.lastCompleted == nil)
        // Not read further in that sync; the other type went on.
        #expect(source.historyQueries.filter { $0 == heartbeat }.count == 1)
        #expect(state.historyAnchors[Self.steps] != nil)

        _ = try await fixture.engine(source).run()
        state = try #require(try fixture.states.load())
        #expect(fixture.server.batches.flatMap(\.samples).count == 2)
        #expect(state.newTypes.isEmpty && !state.rescanPending && state.lastCompleted != nil)
    }

    @Test func onlyAPageWithNothingReadGotNoAnswer() {
        var page = SeriesPage()
        page.short(UUID())
        #expect(!page.gotNoAnswer)
        page.timedOut(UUID())
        #expect(page.gotNoAnswer && page.deferred.count == 2)
        page.add([FakeHealthSource.sample()])
        #expect(!page.gotNoAnswer)
        // Named series are no end of the window, even when Health answered.
        #expect(!HealthChanges(added: [], deleted: [], anchor: nil, deferred: [UUID()]).isEmpty)
    }
}
