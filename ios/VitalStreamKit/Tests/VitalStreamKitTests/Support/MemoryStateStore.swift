@testable import VitalStreamKit

final class MemoryStateStore: SyncStateStore {
    let state = Locked<SyncState?>(nil)

    func load() throws -> SyncState? {
        state.withLock { $0 }
    }

    func delete() throws {
        state.withLock { $0 = nil }
    }

    func save(_ value: SyncState) throws {
        state.withLock { $0 = value }
    }
}
