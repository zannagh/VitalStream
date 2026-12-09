import Foundation

/// The account's history as the server holds it for the pinned phone (`GET /sync/v1/history`): the key epoch and, per
/// group its manifest lists, how many live records it still holds under older epochs.
public struct PhoneHistoryStatus: Decodable, Equatable, Sendable {
    public struct Group: Decodable, Equatable, Sendable, Identifiable {
        public let group: String
        public let groupEpoch: Int64
        public let olderSamples: Int
        public let highWaterSeq: Int64

        public var id: String { group }
    }

    public let keyEpoch: Int64
    public let groups: [Group]

    /// The groups with records left from before, once this phone has sent its history again under `keyEpoch`.
    public func retirable(resentEpoch: Int64?) -> [Group] {
        resentEpoch == keyEpoch ? groups.filter { $0.olderSamples > 0 } : []
    }
}
