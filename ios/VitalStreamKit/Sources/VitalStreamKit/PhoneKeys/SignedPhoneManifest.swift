import CryptoKit
import Foundation

/// The served form `canon(body, signature)`. Parsing is strict: one manifest has exactly one encoding.
struct SignedPhoneManifest {
    let manifest: PhoneManifest
    let body: Data
    let signature: Data
    /// The pinned phone's upload key's agreement to a routine rotation (change 3); empty when there is none.
    let coSignature: Data

    /// Parses and validates the structure: `canon(body, signature)`, or `canon(body, signature, co-signature)` for a
    /// routine rotation only. Signatures are checked by `PhoneManifestVerifier`.
    init(parsing signed: Data) throws {
        do {
            var outer = CanonReader(signed)
            body = try outer.readField()
            signature = try outer.readField(length: Ed25519Signature.signatureSize)
            coSignature = outer.isAtEnd ? Data() : try outer.readField(length: Ed25519Signature.signatureSize)
            try outer.ensureEnd()
            manifest = try Self.decode(body)
            guard try manifest.body() == body, coSignature.isEmpty || manifest.change == .rotation else {
                throw PhoneManifestRefusal.malformed
            }
        } catch is VS1Error {
            throw PhoneManifestRefusal.malformed
        }
    }

    /// Adds the co-signature of the phone the pin lists, `uploadKey` being that phone's upload key, to a signed routine
    /// rotation (change 3), so devices take it as only told to the owner. The phone calls it on the bytes it signed, before
    /// it stores and sends them; a rotation without it asks the owner on every device. Any other change, or bytes that
    /// already carry one, throw `malformed`.
    static func coSigned(_ signed: Data, uploadKey: Curve25519.Signing.PrivateKey) throws -> Data {
        let parsed = try SignedPhoneManifest(parsing: signed)
        guard parsed.manifest.change == .rotation, parsed.coSignature.isEmpty else {
            throw PhoneManifestRefusal.malformed
        }
        let coSignature = try uploadKey.signature(for: try PhoneManifestVerifier.coSignMessage(body: parsed.body))
        return try CanonWriter.encode { writer in
            try writer.add(parsed.body)
            try writer.add(parsed.signature)
            try writer.add(coSignature)
        }
    }

    static func encode(body: Data, signature: Data) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(body)
            try writer.add(signature)
        }
    }

    private static func decode(_ body: Data) throws -> PhoneManifest {
        var reader = CanonReader(body)
        try reader.expect(VS1.name)
        try expectVersion(&reader)
        try reader.expect(PhoneManifest.authority)
        let userId = try reader.readUUID()
        let keyEpoch = try reader.readInt64()
        let counter = try reader.readInt64()
        let signedAt = try reader.readInt64()
        let previousHash = try reader.readField()
        guard let change = KeyChangeKind(rawValue: try reader.readInt64()) else {
            throw PhoneManifestRefusal.malformed
        }
        let identity = try reader.readField(length: Ed25519Signature.publicKeySize)
        let previousKey = try reader.readField()
        let previousSignature = try reader.readField()
        let signingPhone = try reader.readUUID()
        let phones = try decodePhones(try reader.readField())
        let groups = try decodeGroups(try reader.readField())
        let grants = try decodeGrants(try reader.readField())
        try reader.ensureEnd()
        return PhoneManifest(
            userId: userId, keyEpoch: keyEpoch, counter: counter, signedAtMs: signedAt, previousHash: previousHash,
            change: change, identityKey: identity, previousIdentityKey: previousKey,
            previousIdentitySignature: previousSignature, signingPhoneId: signingPhone, phones: phones,
            groups: groups, grants: grants
        )
    }

    private static func expectVersion(_ reader: inout CanonReader) throws {
        switch try reader.readASCII() {
        case VS1.manifestLabel:
            throw PhoneManifestRefusal.downgrade
        case VS1.phoneManifestLabel:
            guard try reader.readInt64() == PhoneManifest.version else {
                throw PhoneManifestRefusal.unknownVersion
            }
        default:
            throw PhoneManifestRefusal.malformed
        }
    }

    private static func decodePhones(_ encoded: Data) throws -> [ManifestPhone] {
        var reader = CanonReader(encoded)
        var phones: [ManifestPhone] = []
        while !reader.isAtEnd {
            let id = try reader.readUUID()
            let sealing = try reader.readField(length: 32)
            let upload = try reader.readField(length: 32)
            phones.append(ManifestPhone(phoneId: id, sealingKey: sealing, uploadKey: upload))
        }
        return phones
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

    private static func decodeGrants(_ encoded: Data) throws -> [ManifestGrant] {
        var reader = CanonReader(encoded)
        var grants: [ManifestGrant] = []
        while !reader.isAtEnd {
            let id = try reader.readUUID()
            let hash = try reader.readField(length: 32)
            grants.append(ManifestGrant(grantId: id, hash: hash))
        }
        return grants
    }
}
