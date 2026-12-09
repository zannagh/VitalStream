import Foundation

/// Whether the phone may offer to retire a group's older records, and if not, why (docs/phone-keys.md, S3). Deleting is
/// offered only for data the phone has shown it no longer has: the group's history was read to its end under this key
/// epoch in a run that dropped nothing of it, no series of it waits to be read again, Health gave records from other
/// sources of every type the server still holds older records of, reaching back at least to the oldest of those (with
/// reading not allowed, Health gives back only this app's own; a permission taken away midway leaves the older pages
/// empty), and the server's count is exactly what is left after this phone's own reseals. The count is a consistency
/// check, not a security control: the server holds the database and can delete anyway.
public enum HistoryOffer: Equatable, Sendable {
    case offer
    case nothingLeft
    /// The re-sync has not read this group in full yet, or one of its series waits to be read again.
    case stillReading
    /// Health gave no records of these types from other sources, or none as old as the server's: reading them may not be
    /// allowed.
    case notRead(types: [String])
    /// The server holds another number than this phone expects: nothing is offered.
    case mismatch(server: Int, expected: Int)

    public static func decide(_ group: PhoneHistoryStatus.Group, keyEpoch: Int64, progress: HistoryResyncProgress?) -> HistoryOffer {
        guard group.olderSamples > 0 else {
            return .nothingLeft
        }
        guard let progress, progress.keyEpoch == keyEpoch, let resync = progress.groups[group.group], resync.historyRead,
              progress.deferredTypes[group.group]?.isEmpty ?? true
        else {
            return .stillReading
        }
        let unread = group.olderTypes
            .filter { (resync.read[$0.type] ?? 0) == 0 || (resync.oldestRead[$0.type] ?? .max) > $0.oldestStartUs }
            .map(\.type)
        guard unread.isEmpty else {
            return .notRead(types: unread)
        }
        return group.olderSamples == resync.expectedOlder ? .offer : .mismatch(server: group.olderSamples, expected: resync.expectedOlder)
    }
}
