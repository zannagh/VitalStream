import Foundation

/// What the phone keeps from the last accepted manifest: the user, the identity key and epoch, the counter and
/// `SHA-256(signed manifest)` (so the identical manifest may be served again).
public struct ManifestPin: Equatable, Sendable, Codable {
    public let userId: UUID
    public let identityKey: Data
    public let keyEpoch: Int64
    public let counter: Int64
    public let manifestHash: Data

    public init(userId: UUID, identityKey: Data, keyEpoch: Int64, counter: Int64, manifestHash: Data) {
        self.userId = userId
        self.identityKey = identityKey
        self.keyEpoch = keyEpoch
        self.counter = counter
        self.manifestHash = manifestHash
    }
}
