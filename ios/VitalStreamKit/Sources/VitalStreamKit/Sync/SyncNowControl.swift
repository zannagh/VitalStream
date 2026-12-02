/// What the "Sync now" button shows, and the line that answers a tap.
public struct SyncNowControl: Equatable, Sendable {
    public let title: String
    public let isEnabled: Bool
    public let showsProgress: Bool

    /// While a run goes on the button shows its step and takes no tap, unless the run is stuck and can be replaced.
    public static func make(isSyncing: Bool, isStuck: Bool, phase: CrashPhase?) -> SyncNowControl {
        guard isSyncing else {
            return SyncNowControl(title: "Sync now", isEnabled: true, showsProgress: false)
        }
        if isStuck {
            return SyncNowControl(title: "Start the sync over", isEnabled: true, showsProgress: false)
        }
        return SyncNowControl(title: phase?.rawValue ?? "Syncing", isEnabled: false, showsProgress: true)
    }

    public static let started = "Sync started."

    /// How the run a tap asked for ended: done, or why it could not go on.
    public static func outcome(completed: Bool, stop: SyncStop?) -> String {
        completed ? "Sync finished." : stop?.explanation ?? "The sync did not finish."
    }
}
