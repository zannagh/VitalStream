import Foundation

/// The associated data of a private key sealed under the root key: `canon("VS1", "rk-seal", user_id, key_epoch, target,
/// group_epoch)`, target `identity` (group epoch 0) or a group name.
public struct RootSealAAD: Equatable, Sendable {
    public static let identityTarget = "identity"

    public let userId: UUID
    public let keyEpoch: Int64
    public let target: String
    public let groupEpoch: Int64

    public init(userId: UUID, keyEpoch: Int64, target: String, groupEpoch: Int64) {
        self.userId = userId
        self.keyEpoch = keyEpoch
        self.target = target
        self.groupEpoch = groupEpoch
    }

    public func encoded() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.rootSealLabel)
            try writer.add(userId)
            try writer.add(keyEpoch)
            try writer.addASCII(target)
            try writer.add(groupEpoch)
        }
    }
}
