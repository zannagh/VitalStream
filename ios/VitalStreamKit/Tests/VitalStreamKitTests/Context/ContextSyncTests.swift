import Foundation
import Testing
@testable import VitalStreamKit

/// Context data under the sync's own guards: "Sync now", the status line and the run lease.
@Suite struct ContextSyncTests {
    private static let heartRate = "HKQuantityTypeIdentifierHeartRate"
    private let fixture = try! SyncFixture()

    @Test func syncNowEndsTheContextPauseToo() async throws {
        let engine = fixture.engine(FakeHealthSource([:]))
        _ = try await engine.run()
        fixture.states.state.withLock { $0?.contextPausedUntil = FakeSyncServer.now.addingTimeInterval(SyncState.contextPause) }

        engine.clearPause()

        #expect(fixture.states.state.withLock { $0?.contextPausedUntil } == nil)
    }

    @Test func contextOffIsAWaitNotAFailure() {
        #expect(SyncStop.contextOff.isWaiting)
        #expect(!SyncStop.contextOff.isFailure)
    }

    @Test func aRunReplacedAfterTheToggleWasAskedStillSendsNothing() async throws {
        let base = FakeHealthSource([Self.heartRate: [([FakeHealthSource.sample()], [])]])
        let held = Locked<SyncEngine?>(nil)
        // The newer run begins between the toggle check and the request.
        let source = ReplacingSource(base: base) { _ = held.withLock { $0 }?.lease.begin() }
        let engine = fixture.engine(source)
        held.withLock { $0 = engine }

        await #expect(throws: CancellationError.self) { try await engine.run() }

        #expect(fixture.server.batches.isEmpty)
    }
}

/// A source that allows every upload, and does `asked` each time it is asked.
private struct ReplacingSource: HealthChangeSource {
    let base: FakeHealthSource
    let asked: @Sendable () -> Void

    var types: [String] { base.types }

    func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        try await base.changes(of: type, in: window, after: anchor, limit: limit)
    }

    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        .gone
    }

    func mayUpload(type: String) -> Bool {
        asked()
        return true
    }
}
