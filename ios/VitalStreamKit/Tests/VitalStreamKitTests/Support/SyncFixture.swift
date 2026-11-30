import Foundation
@testable import VitalStreamKit

/// A paired phone, its fake server and its in-memory stores.
struct SyncFixture {
    let server = FakeSyncServer()
    let store = InMemoryCredentialStore()
    let states = MemoryStateStore()
    let record: PairingRecord

    init() throws {
        record = try server.state.withLock { $0.keys }.pairing(deviceId: UUID())
        try store.save(try JSONEncoder().encode(record), in: .pairing)
    }

    var gate: ManifestGate {
        ManifestGate(store: store, device: server, now: { FakeSyncServer.now })
    }

    func engine(_ source: FakeHealthSource, device: (any DeviceRequesting)? = nil) -> SyncEngine {
        SyncEngine(
            store: store, device: device ?? server, source: source, states: states,
            now: { FakeSyncServer.now }, wait: { _ in })
    }

    func change(_ body: (inout FakeSyncServer.State) -> Void) {
        server.state.withLock { body(&$0) }
    }

    func stop(of body: () async throws -> Void) async -> SyncStop? {
        do {
            try await body()
            return nil
        } catch {
            return error as? SyncStop
        }
    }
}
