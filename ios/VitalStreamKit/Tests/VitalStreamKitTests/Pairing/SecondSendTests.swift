import Foundation
import Testing
@testable import VitalStreamKit

/// A request the server refused with the new secret is sent again with the current one: only if it may still go.
struct SecondSendTests {
    @Test func afterARefusedNewSecretTheRequestAsksAgain() async throws {
        let (urlSession, base) = StubURLProtocol.session { _ in (401, [:], Data()) }
        let store = try PairingFixtures.paired(base, secret: DeviceSecret.random())
        let pending = DeviceSecret.random()
        try store.save(pending.bytes, in: .pendingSecret)
        try store.save(pending.hash, in: .pendingAcknowledged)
        let device = DeviceSession(store: store, session: urlSession)
        let asked = Locked(0)

        await #expect(throws: DeviceSessionError.withdrawn) {
            try await device.send("sync/v1/batches", method: "POST", body: Data([1])) {
                let count = asked.withLock { count in
                    count += 1
                    return count
                }
                if count > 1 {
                    throw DeviceSessionError.withdrawn
                }
            }
        }

        #expect(StubURLProtocol.recorded(for: base).count == 1)
    }
}
