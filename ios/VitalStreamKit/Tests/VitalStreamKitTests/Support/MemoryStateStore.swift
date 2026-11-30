@testable import VitalStreamKit

final class MemoryStateStore: SyncStateStore {
    let state = Locked<SyncState?>(nil)

    func load() throws -> SyncState? {
        state.withLock { $0 }
    }

    func save(_ value: SyncState) throws {
        state.withLock { $0 = value }
    }
}
