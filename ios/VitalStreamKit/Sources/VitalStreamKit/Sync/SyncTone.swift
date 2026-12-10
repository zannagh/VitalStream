/// The kind of a sync status, which picks its colour and symbol.
public enum SyncTone: Equatable, Sendable {
    /// Everything is sent.
    case ok
    /// Working, or nothing to say yet.
    case info
    /// Waiting for something that will pass.
    case warn
    /// Stopped until someone acts.
    case error
}
