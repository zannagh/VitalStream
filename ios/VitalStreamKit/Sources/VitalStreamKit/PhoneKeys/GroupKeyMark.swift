import Foundation

/// The newest key seen for a group and the key epoch it was last listed in.
public struct GroupKeyMark: Equatable, Sendable {
    public let group: String
    public let groupEpoch: Int64
    public let publicKey: Data
    public let keyEpoch: Int64
}
