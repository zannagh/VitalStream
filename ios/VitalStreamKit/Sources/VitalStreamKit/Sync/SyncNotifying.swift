/// Tells the owner about the keys while the app is not open.
public protocol SyncNotifying: Sendable {
    /// Sync is stopped because of the keys.
    func syncStopped(_ explanation: String) async
}
