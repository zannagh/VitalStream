import Foundation

/// The current X25519 public key of one key group in a manifest.
public struct ManifestGroupKey: Equatable, Sendable {
    public let group: String
    public let groupEpoch: Int64
    public let publicKey: Data

    public init(group: String, groupEpoch: Int64, publicKey: Data) {
        self.group = group
        self.groupEpoch = groupEpoch
        self.publicKey = publicKey
    }
}
