import Foundation
@testable import VitalStreamKit

/// A paired phone, its fake server and its in-memory stores.
struct SyncFixture {
    let server = FakeSyncServer()
    let store = InMemoryCredentialStore()
    let states = MemoryStateStore()
    let record: PairingRecord
    /// The phone's clock; the server's freshness statement follows it.
    let clock = Locked(FakeSyncServer.now)

    init() throws {
        record = try server.state.withLock { $0.keys }.pairing(deviceId: UUID())
        try store.save(try JSONEncoder().encode(record), in: .pairing)
    }

    var gate: ManifestGate {
        ManifestGate(store: store, device: server, now: { FakeSyncServer.now })
    }

    func engine(
        _ source: any HealthChangeSource, device: (any DeviceRequesting)? = nil, bulkAllowed: Bool = true, ownBundleId: String? = nil
    ) -> SyncEngine {
        engine(source, device: device, ownBundleId: ownBundleId, permission: { UploadPermission(recent: true, history: bulkAllowed) })
    }

    func engine(
        _ source: any HealthChangeSource, device: (any DeviceRequesting)? = nil,
        summaries: (any QuantityDayReading)? = nil, ownBundleId: String? = nil, permission: @escaping @Sendable () async -> UploadPermission
    ) -> SyncEngine {
        SyncEngine(
            store: store, device: device ?? server, source: source, states: states,
            now: { [clock] in clock.withLock { $0 } }, permission: permission, summaries: summaries, ownBundleId: ownBundleId, wait: { _ in })
    }

    /// Moves the phone's clock, and the server's statement with it.
    func advance(by interval: TimeInterval) {
        clock.withLock { $0 = $0.addingTimeInterval(interval) }
        change { $0.statementAge -= interval }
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
