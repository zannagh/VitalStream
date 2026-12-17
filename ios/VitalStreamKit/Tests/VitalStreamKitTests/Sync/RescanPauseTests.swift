import Foundation
import Testing
@testable import VitalStreamKit

/// "Sync now" arriving while a re-scan has read the saved state but not yet written it back.
@Suite struct RescanPauseTests {
    private let fixture = try! SyncFixture()

    @Test func syncNowBetweenARescansLoadAndItsSaveEndsThePause() async throws {
        let store = ClearingStateStore(fixture.states)
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: FakeHealthSource([:]), states: store,
            now: { FakeSyncServer.now }, phoneKeys: fixture.phoneKeys, wait: { _ in })
        store.engine.withLock { $0 = engine }
        var saved = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        saved.scan = SyncState.currentScan - 1
        saved.pausedUntil = FakeSyncServer.now.addingTimeInterval(3600)
        saved.contextPausedUntil = FakeSyncServer.now.addingTimeInterval(3600)
        fixture.states.state.withLock { $0 = saved }
        store.armed.withLock { $0 = true }

        _ = try await engine.run()

        #expect(!store.armed.withLock { $0 })
        let state = fixture.states.state.withLock { $0 }
        #expect(state?.pausedUntil == nil)
        #expect(state?.contextPausedUntil == nil)
        #expect(state?.needsRescan == false)
    }
}

/// Hands out the saved state, then has "Sync now" clear the pause before the caller gets it, once when armed.
private final class ClearingStateStore: SyncStateStore {
    let armed = Locked(false)
    let engine = Locked<SyncEngine?>(nil)
    private let base: MemoryStateStore

    init(_ base: MemoryStateStore) {
        self.base = base
    }

    func load() throws -> SyncState? {
        let state = try base.load()
        let fire = armed.withLock { armed in
            defer { armed = false }
            return armed
        }
        if fire {
            engine.withLock { $0 }?.clearPause()
        }
        return state
    }

    func save(_ state: SyncState) throws {
        try base.save(state)
    }

    func delete() throws {
        try base.delete()
    }
}
