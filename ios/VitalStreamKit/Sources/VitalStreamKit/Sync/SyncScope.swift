/// How much one sync reads. Ordered: a request for more than the running sync reads runs it again with more.
public enum SyncScope: Int, Comparable, Sendable {
    /// The recent window only, for a background wake with seconds to spare: no history, no history re-sync, no deferred
    /// series, no write queue and no summaries. It does not count as a completed sync.
    case recentOnly
    /// Everything.
    case full

    public static func < (lhs: SyncScope, rhs: SyncScope) -> Bool {
        lhs.rawValue < rhs.rawValue
    }
}
