import Foundation

/// The account's history as the server holds it for the pinned phone (`GET /sync/v1/history`): the key epoch and, per
/// group its manifest lists, how many live records it still holds under older epochs.
public struct PhoneHistoryStatus: Decodable, Equatable, Sendable {
    public struct Group: Decodable, Equatable, Sendable, Identifiable {
        public let group: String
        public let groupEpoch: Int64
        public let olderSamples: Int
        public let highWaterSeq: Int64
        /// The types the server still holds older records of.
        public let olderTypes: [String]

        public var id: String { group }
    }

    public let keyEpoch: Int64
    public let groups: [Group]

}
