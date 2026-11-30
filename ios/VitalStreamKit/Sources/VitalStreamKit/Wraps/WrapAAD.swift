import Foundation

/// The associated data of a stored key wrap: `canon("VS1", "wrap", user_id, wrap_id, kind, key_epoch, target,
/// group_epoch, kdf, pepper_id)`. Kind is passphrase, recovery or credential; target is root or a group name; group
/// epoch is 0 for root; pepper id is empty without a pepper.
public struct WrapAAD: Equatable, Sendable {
    public static let passphraseKind = "passphrase"
    public static let recoveryKind = "recovery"
    public static let credentialKind = "credential"
    public static let rootTarget = "root"

    public let userId: UUID
    public let wrapId: UUID
    public let kind: String
    public let keyEpoch: Int64
    public let target: String
    public let groupEpoch: Int64
    public let kdfField: Data
    public let pepperId: String

    public init(
        userId: UUID,
        wrapId: UUID,
        kind: String,
        keyEpoch: Int64,
        target: String,
        groupEpoch: Int64,
        kdfField: Data,
        pepperId: String
    ) {
        self.userId = userId
        self.wrapId = wrapId
        self.kind = kind
        self.keyEpoch = keyEpoch
        self.target = target
        self.groupEpoch = groupEpoch
        self.kdfField = kdfField
        self.pepperId = pepperId
    }

    public func encoded() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.wrapLabel)
            try writer.add(userId)
            try writer.add(wrapId)
            try writer.addASCII(kind)
            try writer.add(keyEpoch)
            try writer.addASCII(target)
            try writer.add(groupEpoch)
            try writer.add(kdfField)
            try writer.add(pepperId)
        }
    }
}
