import Foundation

/// The sync as the coordinator drives it.
public protocol SyncRunning: Sendable {
    /// What the running sync is doing, for the status and the watchdog.
    var activity: SyncActivity { get }
    func run(_ scope: SyncScope) async throws -> SyncReport
    func confirm(_ change: KeyChange) async throws
    /// Ends a pause the server asked for, so the next run tries again ("Sync now").
    func clearPause()
    func savedState() -> SyncState?
    /// When each type last sent something, since the app started.
    func lastSeen() -> [String: Date]
}

extension SyncRunning {
    /// A full sync.
    public func run() async throws -> SyncReport {
        try await run(.full)
    }
}
