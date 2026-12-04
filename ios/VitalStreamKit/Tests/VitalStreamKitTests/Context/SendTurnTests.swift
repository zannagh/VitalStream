import Foundation
import Testing
@testable import VitalStreamKit

/// A batch waits behind other requests on the device session: whether it may still go is asked when its turn came.
struct SendTurnTests {
    @Test(.timeLimit(.minutes(1))) func contextTurnedOffWhileABatchWaitsItsTurnSendsNothing() async throws {
        let (urlSession, base) = HoldingURLProtocol.session()
        let store = try PairingFixtures.paired(base, secret: DeviceSecret.random())
        let device = DeviceSession(store: store, session: urlSession)
        let slow = Task { try await device.send("sync/v1/notices", method: "GET") }
        while HoldingURLProtocol.log(for: base).isEmpty {
            await Task.yield()
        }
        let allowed = Locked(true)
        let uploader = BatchUploader(device: device, wait: { _ in }, now: { FakeSyncServer.now })
        let waiting = Task {
            try await uploader.delete([UUID()], mayGo: { allowed.withLock { $0 } })
        }
        // The deletion is queued behind the slow request.
        try await Task.sleep(for: .milliseconds(50))
        allowed.withLock { $0 = false }
        slow.cancel()
        _ = await slow.result

        try await waiting.value

        // Only the slow request ever started (its "stop" is logged whenever the system gets to it).
        #expect(HoldingURLProtocol.log(for: base).filter { $0 == "start" }.count == 1)
    }

    @Test func theNetworkChangingWhileAHistoryBatchWaitsItsTurnSendsNothing() async throws {
        let fixture = try SyncFixture()
        let history = Locked(true)
        let device = WaitingDevice(server: fixture.server) { history.withLock { $0 = false } }
        let source = FakeHealthSource(["HKQuantityTypeIdentifierHeartRate": [([FakeHealthSource.sample()], [])]])
        let engine = fixture.engine(source, device: device, permission: {
            UploadPermission(recent: true, history: history.withLock { $0 })
        })

        let stop = await fixture.stop { _ = try await engine.run() }

        #expect(stop == .waitingForWiFiOrPower)
        #expect(fixture.server.batches.isEmpty)
    }
}
