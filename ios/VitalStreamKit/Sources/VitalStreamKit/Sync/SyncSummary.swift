/// What the sync status chip and the line under it say. The first that applies wins: offline, then a sync running,
/// then why the last one stopped, then whether one has ever completed.
public struct SyncSummary: Equatable, Sendable {
    public let tone: SyncTone
    public let label: String
    public let detail: String

    public static func make(
        isOnline: Bool, isSyncing: Bool, phase: CrashPhase? = nil, stop: SyncStop?, hasCompleted: Bool
    ) -> SyncSummary {
        guard isOnline else {
            return SyncSummary(tone: .warn, label: "Offline", detail: "New health data is sent when the connection is back.")
        }
        if isSyncing {
            let what = hasCompleted ? "Sending new health data." : "Sending your history. This can take several runs."
            return SyncSummary(tone: .info, label: "Syncing", detail: (phase.map { "\($0.rawValue). " } ?? "") + what)
        }
        if let stop {
            return SyncSummary(tone: stop.isWaiting ? .warn : .error, label: stop.label, detail: stop.explanation)
        }
        guard hasCompleted else {
            return SyncSummary(tone: .info, label: "Not synced yet", detail: "Allow access to Health, then sync.")
        }
        return SyncSummary(tone: .ok, label: "Up to date", detail: "Everything read so far is on your server.")
    }
}
