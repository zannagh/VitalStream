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
        let manifest = try await engine.verifiedManifest(for: record)
        let old = SyncRun(
            record: record, manifest: manifest, state: SyncState(deviceId: record.deviceId, now: FakeSyncServer.now),
            lease: engine.lease.begin())
        _ = try await engine.run()
        let saved = try fixture.states.load()
        #expect(throws: CancellationError.self) { try engine.save(old) }
        #expect(throws: CancellationError.self) { try engine.requireSamePairing(old) }
        #expect(try fixture.states.load() == saved)
    }
}
