/// Where the sync state is kept.
public protocol SyncStateStore: Sendable {
    /// The state, or nil when there is none. Throws when it cannot be read.
    func load() throws -> SyncState?
    func save(_ state: SyncState) throws
    /// Removes the state; no error when there is none.
    func delete() throws
}
