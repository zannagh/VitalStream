/// What woke the app for a sync in the background.
public enum WakeTrigger: String, Codable, Sendable, CaseIterable {
    /// HealthKit's background delivery: new samples of an observed type.
    case observer
    /// The background refresh task.
    case refresh
    /// The background processing task.
    case processing
    /// The iPhone was unlocked after a sync was skipped because it was locked.
    case unlock

    /// What the wake syncs: only the processing task has time for the history.
    public var scope: SyncScope {
        self == .processing ? .full : .recentOnly
    }

    /// Whether the wake asks iOS for time of its own. The background tasks bring theirs, and a processing task may run
    /// far longer than the half minute a wake can ask for.
    var holdsOwnTime: Bool {
        self == .observer || self == .unlock
    }

    public var label: String {
        switch self {
        case .observer: "Health update"
        case .refresh: "Background refresh"
        case .processing: "Background processing"
        case .unlock: "Unlock"
        }
    }
}
