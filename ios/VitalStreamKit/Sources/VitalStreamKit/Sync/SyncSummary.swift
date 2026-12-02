/// The status line of the sync pill.
public struct SyncSummary: Equatable, Sendable {
    public let tone: SyncTone
    public let label: String
    public let detail: String

    public static func make(
        isOnline: Bool, isSyncing: Bool, phase: CrashPhase? = nil, stop: SyncStop?, hasCompleted: Bool
    ) -> SyncSummary {
        if !isOnline {
            return SyncSummary(tone: .warn, label: "Offline", detail: "New health data is sent when the connection is back.")
        }
        if isSyncing {
            let step = phase.map { $0.rawValue + ". " } ?? ""
            return SyncSummary(
                tone: .info, label: "Syncing",
                detail: step + (hasCompleted ? "Sending new health data." : "Sending your history. This can take several runs."))
        }
        if let stop {
            return SyncSummary(tone: stop.isWaiting ? .warn : .error, label: stop.label, detail: stop.explanation)
        }
        return hasCompleted
            ? SyncSummary(tone: .ok, label: "Up to date", detail: "Everything read so far is on your server.")
            : SyncSummary(tone: .info, label: "Not synced yet", detail: "Allow access to Health, then sync.")
    }
}
