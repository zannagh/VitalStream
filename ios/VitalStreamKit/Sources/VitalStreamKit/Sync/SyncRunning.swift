/// The sync as the coordinator drives it.
public protocol SyncRunning: Sendable {
    func run() async throws -> SyncReport
    func confirm(_ change: KeyChange) async throws
    func savedState() -> SyncState?
}
