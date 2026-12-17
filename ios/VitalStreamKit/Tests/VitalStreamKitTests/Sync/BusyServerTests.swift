import Foundation
import Testing
@testable import VitalStreamKit

/// A server that asks to come back shortly, and requests that must not run next to each other.
struct BusyServerTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"

    private func source() -> FakeHealthSource {
        FakeHealthSource([Self.heart: [([FakeHealthSource.sample()], [])]])
    }

    /// The request of a run that was given up on is off the line before the next one starts.
    @Test(.timeLimit(.minutes(1))) func aCancelledUploadEndsBeforeTheNextOneStarts() async throws {
        let (urlSession, base) = HoldingURLProtocol.session()
        let store = try PairingFixtures.paired(base, secret: DeviceSecret.random())
        let device = DeviceSession(store: store, session: urlSession)
        let abandoned = Task { try await device.send("sync/v1/batches", method: "POST", body: Data([1])) }
        while HoldingURLProtocol.log(for: base).isEmpty {
            await Task.yield()
        }
        let next = Task { try await device.send("sync/v1/batches", method: "POST", body: Data([2])) }
        // The second waits for its turn.
        try await Task.sleep(for: .milliseconds(50))
        #expect(HoldingURLProtocol.log(for: base) == ["start"])
        abandoned.cancel()
        await #expect(throws: (any Error).self) { try await abandoned.value }
        _ = try await next.value
        #expect(HoldingURLProtocol.log(for: base) == ["start", "stop", "start"])
    }

    @Test func aShortRetryAfterIsAShortWaitAndNoPause() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.postFailures = Array(repeating: APIError.retryLater(after: 1), count: 5) }
        let waits = Locked<[Duration]>([])
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: source(), states: fixture.states,
            now: { FakeSyncServer.now }, phoneKeys: fixture.phoneKeys, wait: { wait in waits.withLock { $0.append(wait) } })
        #expect(try await engine.run().uploaded == 1)
        #expect(waits.withLock { $0 } == [1, 2, 4, 8, 15].map { .seconds($0) })
        #expect(Set(fixture.server.posts.map(\.body)).count == 1)
        #expect(try fixture.states.load()?.pausedUntil == nil)
    }

    @Test func aServerThatStaysBusyIsCalledBusyAndDoesNotPauseTheSync() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.postFailures = Array(repeating: APIError.retryLater(after: 1), count: 100) }
        let stop = await fixture.stop { _ = try await fixture.engine(source()).run() }
        #expect(stop == .serverBusy)
        #expect(fixture.server.posts.count == BatchUploader.busyAttempts)
        #expect(try fixture.states.load()?.pausedUntil == nil)
        fixture.change { $0.postFailures = [] }
        #expect(try await fixture.engine(source()).run().uploaded == 1)
    }

    @Test func theStatusNamesTheRealReason() {
        #expect(SyncErrors.stop(for: APIError.retryLater(after: 1)) as? SyncStop == .serverBusy)
        #expect(SyncErrors.stop(for: APIError.status(502)) as? SyncStop == .serverError(502))
        #expect(SyncErrors.stop(for: URLError(.notConnectedToInternet)) as? SyncStop == .offline)
        let until = SyncStop.limitReached(until: FakeSyncServer.now)
        let labels = [SyncStop.serverBusy, .serverError(502), .offline, .serverTimedOut, until].map(\.label)
        #expect(Set(labels).count == labels.count)
        #expect(SyncStop.serverBusy.isWaiting && SyncStop.serverError(502).isWaiting)
    }

    @Test(arguments: [200, 204, 404, 429, 503]) func onlyA2xxFromAliveIsHealthy(status: Int) async {
        let (session, base) = StubURLProtocol.session { _ in (status, [:], Data()) }
        #expect(await ServerHealth.isHealthy(base, session: session) == (200..<300).contains(status))
        #expect(StubURLProtocol.recorded(for: base).map { $0.url?.path } == ["/alive"])
    }

    /// A long `Retry-After` that is still short enough to wait out must not stretch the waiting past the budget.
    @Test func theWaitsForABusyServerStayAboutTwoMinutes() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.postFailures = Array(repeating: APIError.retryLater(after: 60), count: 100) }
        let waits = Locked<[Duration]>([])
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: source(), states: fixture.states,
            now: { FakeSyncServer.now }, phoneKeys: fixture.phoneKeys, wait: { wait in waits.withLock { $0.append(wait) } })
        let stop = await fixture.stop { _ = try await engine.run() }
        #expect(stop == .serverBusy)
        #expect(waits.withLock { $0 } == [60, 60].map { .seconds($0) })
    }

    @Test func syncNowSaysWhatItDoes() {
        #expect(SyncNowControl.make(isSyncing: false, isStuck: false, phase: nil).isEnabled)
        let running = SyncNowControl.make(isSyncing: true, isStuck: false, phase: .recent)
        #expect(!running.isEnabled && running.showsProgress && running.title == CrashPhase.recent.rawValue)
        #expect(SyncNowControl.make(isSyncing: true, isStuck: true, phase: .recent).isEnabled)
        #expect(SyncNowControl.outcome(completed: true, stop: nil) == "Sync finished.")
        #expect(SyncNowControl.outcome(completed: false, stop: .waitingForWiFiOrPower)
            == SyncStop.waitingForWiFiOrPower.explanation)
    }
}
