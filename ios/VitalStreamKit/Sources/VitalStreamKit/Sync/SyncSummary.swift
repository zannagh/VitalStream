/// The status line of the sync pill.
public struct SyncSummary: Equatable, Sendable {
    public let tone: SyncTone
    public let label: String
    public let detail: String

    public static func make(isOnline: Bool, isSyncing: Bool, stop: SyncStop?, hasCompleted: Bool) -> SyncSummary {
        if !isOnline {
            return SyncSummary(tone: .warn, label: "Offline", detail: "New health data is sent when the connection is back.")
        }
        if isSyncing {
            return SyncSummary(
                tone: .info, label: "Syncing",
                detail: hasCompleted ? "Sending new health data." : "Sending your history. This can take several runs.")
        }
        if let stop {
            let waiting = [.offline, .tryLater, .healthLocked].contains(stop)
            return SyncSummary(
                tone: waiting ? .warn : .error, label: waiting ? "Waiting" : "Sync stopped", detail: stop.explanation)
        }
        return hasCompleted
            ? SyncSummary(tone: .ok, label: "Up to date", detail: "Everything read so far is on your server.")
            : SyncSummary(tone: .info, label: "Not synced yet", detail: "Allow access to Health, then sync.")
    }
}
