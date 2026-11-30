/// Tells the owner about the server's keys while the app is not open.
public protocol SyncNotifying: Sendable {
    /// The keys were rotated and signed by the previous identity key.
    func keysRotated() async
    /// Sync is stopped because of the server's keys.
    func syncStopped(_ explanation: String) async
}
