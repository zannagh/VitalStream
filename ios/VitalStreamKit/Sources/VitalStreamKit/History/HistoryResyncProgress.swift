import Foundation

/// The phone's own record of a history re-sync, for deciding what it may offer to retire (`HistoryOffer`).
public struct HistoryResyncProgress: Equatable, Sendable {
    public let keyEpoch: Int64
    public let groups: [String: GroupResync]
    public let deferredTypes: [String: Set<String>]
}
