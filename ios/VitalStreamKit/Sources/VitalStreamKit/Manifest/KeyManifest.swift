import Foundation

/// A user's key manifest, signed by the identity key. Body = `canon("VS1", "manifest", user_id, key_epoch, counter,
/// ik_public, qsk_public, groups, prev_ik_public, prev_ik_sig, for_cause)`, where `groups` is the nested
/// `canon(group, group_epoch, public_key, …)` in ordinal order of the group names, both `prev` fields are empty unless
/// the identity key was rotated into this key epoch, and `for_cause` is the int64 1 for a rotation because a key may
/// have leaked, otherwise 0.
public struct KeyManifest: Equatable, Sendable {
    public let userId: UUID
    public let keyEpoch: Int64
    /// Increases with every manifest, across key epochs; the server follows unix milliseconds.
    public let counter: Int64
    public let identityKey: Data
    public let queueSigningKey: Data
    public let groups: [ManifestGroupKey]
    public let previousIdentityKey: Data?
    public let previousIdentitySignature: Data?
    public let forCause: Bool

    public init(
        userId: UUID,
        keyEpoch: Int64,
        counter: Int64,
        identityKey: Data,
        queueSigningKey: Data,
        groups: [ManifestGroupKey],
        previousIdentityKey: Data? = nil,
        previousIdentitySignature: Data? = nil,
        forCause: Bool = false
    ) {
        self.userId = userId
        self.keyEpoch = keyEpoch
        self.counter = counter
        self.identityKey = identityKey
        self.queueSigningKey = queueSigningKey
        self.groups = groups
        self.previousIdentityKey = previousIdentityKey
        self.previousIdentitySignature = previousIdentitySignature
        self.forCause = forCause
    }

    /// The group key for `group`, if the manifest lists it.
    public func groupKey(for group: String) -> ManifestGroupKey? {
        groups.first { $0.group == group }
    }

    /// The signed body. Throws `ManifestRefusal.malformed` when a rule is broken.
    func body() throws -> Data {
        try ManifestRules.validate(self)
        var groupsWriter = CanonWriter()
        for group in groups {
            try groupsWriter.addASCII(group.group)
            try groupsWriter.add(group.groupEpoch)
            try groupsWriter.add(group.publicKey)
        }
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.manifestLabel)
            try writer.add(userId)
            try writer.add(keyEpoch)
            try writer.add(counter)
            try writer.add(identityKey)
            try writer.add(queueSigningKey)
            try writer.add(groupsWriter.bytes)
            try writer.add(previousIdentityKey ?? Data())
            try writer.add(previousIdentitySignature ?? Data())
            try writer.add(Int64(forCause ? 1 : 0))
        }
    }

    /// The message the previous identity key signs: `canon("VS1", "ik-rotate", user_id, prev_ik_public, ik_public,
    /// key_epoch, for_cause)`.
    func rotationMessage(previousIdentityKey previous: Data) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.identityRotationLabel)
            try writer.add(userId)
            try writer.add(previous)
            try writer.add(identityKey)
            try writer.add(keyEpoch)
            try writer.add(Int64(forCause ? 1 : 0))
        }
    }
}
