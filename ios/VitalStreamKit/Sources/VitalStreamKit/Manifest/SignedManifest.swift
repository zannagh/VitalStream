import Foundation

/// The served form of a manifest: `canon(body, ed25519_signature)`. Parsing is strict: the body must re-encode to
/// exactly the signed bytes and nothing may follow the signature.
public struct SignedManifest: Sendable {
    public let manifest: KeyManifest
    public let body: Data
    public let signature: Data

    /// Parses and validates the structure only; no signature is checked here. A server-made manifest is trusted only through
    /// the hash of the pin that names it (`PhoneManifestSteps.handover`).
    public init(parsing signed: Data) throws {
        do {
            var outer = CanonReader(signed)
            let body = try outer.readField()
            let signature = try outer.readField(length: Ed25519Signature.signatureSize)
            try outer.ensureEnd()
            let manifest = try Self.decodeBody(body)
            guard try manifest.body() == body else {
                throw ManifestRefusal.malformed
            }
            self.manifest = manifest
            self.body = body
            self.signature = signature
        } catch is VS1Error {
            throw ManifestRefusal.malformed
        }
    }

    private static func decodeBody(_ body: Data) throws -> KeyManifest {
        var reader = CanonReader(body)
        try reader.expect(VS1.name)
        try reader.expect(VS1.manifestLabel)
        let userId = try reader.readUUID()
        let keyEpoch = try reader.readInt64()
        let counter = try reader.readInt64()
        let identity = try reader.readField(length: Ed25519Signature.publicKeySize)
        let queueSigning = try reader.readField(length: Ed25519Signature.publicKeySize)
        let groups = try decodeGroups(try reader.readField())
        let previous = try reader.readField()
        let previousSignature = try reader.readField()
        let forCause = try reader.readInt64()
        try reader.ensureEnd()
        guard forCause == 0 || forCause == 1 else {
            throw ManifestRefusal.malformed
        }
        return KeyManifest(
            userId: userId, keyEpoch: keyEpoch, counter: counter, identityKey: identity,
            queueSigningKey: queueSigning, groups: groups,
            previousIdentityKey: previous.isEmpty ? nil : previous,
            previousIdentitySignature: previousSignature.isEmpty ? nil : previousSignature,
            forCause: forCause == 1
        )
    }

    private static func decodeGroups(_ encoded: Data) throws -> [ManifestGroupKey] {
        var reader = CanonReader(encoded)
        var groups: [ManifestGroupKey] = []
        while !reader.isAtEnd {
            let name = try reader.readASCII()
            let epoch = try reader.readInt64()
            let key = try reader.readField(length: 32)
            groups.append(ManifestGroupKey(group: name, groupEpoch: epoch, publicKey: key))
        }
        return groups
    }
}
