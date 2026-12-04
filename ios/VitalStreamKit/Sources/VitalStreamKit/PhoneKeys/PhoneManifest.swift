import Foundation

/// An account's key list, signed by an identity key that only a phone holds. Layout: `docs/phone-keys.md`.
public struct PhoneManifest: Equatable, Sendable {
    public static let version: Int64 = 2
    public static let authority = "phone"
    public static let maxGrants = 256

    public let userId: UUID
    public let keyEpoch: Int64
    public let counter: Int64
    public internal(set) var signedAtMs: Int64
    public let previousHash: Data
    public let change: KeyChangeKind
    public let identityKey: Data
    public var previousIdentityKey = Data()
    public var previousIdentitySignature = Data()
    public let signingPhoneId: UUID
    public let phones: [ManifestPhone]
    public let groups: [ManifestGroupKey]
    public let grants: [ManifestGrant]

    /// Whether the previous identity key has to sign too.
    public var changesIdentity: Bool {
        change == .handover || change == .rotation || change == .rotationForCause
    }

    /// The signed body. Throws `PhoneManifestRefusal.malformed` when a rule is broken.
    func body() throws -> Data {
        try PhoneManifestRules.validate(self)
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.phoneManifestLabel)
            try writer.add(Self.version)
            try writer.add(Self.authority)
            try writer.add(userId)
            try writer.add(keyEpoch)
            try writer.add(counter)
            try writer.add(signedAtMs)
            try writer.add(previousHash)
            try writer.add(change.rawValue)
            try writer.add(identityKey)
            try writer.add(previousIdentityKey)
            try writer.add(previousIdentitySignature)
            try writer.add(signingPhoneId)
            try writer.add(try encodedPhones())
            try writer.add(try encodedGroups())
            try writer.add(try encodedGrants())
        }
    }

    /// What the previous identity key signs when the identity key changes.
    func changeMessage() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.keyChangeLabel)
            try writer.add(Self.version)
            try writer.add(userId)
            try writer.add(previousIdentityKey)
            try writer.add(identityKey)
            try writer.add(keyEpoch)
            try writer.add(change.rawValue)
            try writer.add(previousHash)
        }
    }

    private func encodedPhones() throws -> Data {
        try CanonWriter.encode { writer in
            for phone in phones {
                try writer.add(phone.phoneId)
                try writer.add(phone.sealingKey)
                try writer.add(phone.uploadKey)
            }
        }
    }

    private func encodedGroups() throws -> Data {
        try CanonWriter.encode { writer in
            for group in groups {
                try writer.addASCII(group.group)
                try writer.add(group.groupEpoch)
                try writer.add(group.publicKey)
            }
        }
    }

    private func encodedGrants() throws -> Data {
        try CanonWriter.encode { writer in
            for grant in grants {
                try writer.add(grant.grantId)
                try writer.add(grant.hash)
            }
        }
    }
}
