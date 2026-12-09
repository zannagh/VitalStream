import Foundation

/// One group's part of a history re-sync under phone keys (docs/phone-keys.md, S3), kept in `SyncState`: what the server
/// held under older epochs when it began, how many of those this phone sealed again (as the server answered), how many
/// records Health gave per type from other sources than this app and the oldest start among them (with reading not
/// allowed, Health still gives back what this app wrote), and whether the group's history was read to its end in a run
/// that dropped nothing of it.
public struct GroupResync: Codable, Equatable, Sendable {
    public var baseline: Int
    public var resealed = 0
    public var read: [String: Int] = [:]
    /// Per type, the oldest start read from other sources, in microseconds.
    public var oldestRead: [String: Int64] = [:]
    public var historyRead = false

    public init(baseline: Int) {
        self.baseline = baseline
    }

    /// What the server should still hold under older epochs, if nothing but this phone's reseals changed it.
    public var expectedOlder: Int {
        max(baseline - resealed, 0)
    }
}
