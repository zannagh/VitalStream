/// The two background tasks. Their identifiers are listed in the app's `BGTaskSchedulerPermittedIdentifiers`.
public enum BackgroundSyncKind: String, CaseIterable, Sendable {
    /// A short incremental sync.
    case refresh = "me.zannagh.vitalstream.refresh"
    /// A longer run, for backfilling history.
    case processing = "me.zannagh.vitalstream.processing"
}
