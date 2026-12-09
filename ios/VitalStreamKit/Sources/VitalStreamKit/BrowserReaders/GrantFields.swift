import CryptoKit
import Foundation

/// The fields every grant kind shares (docs/web-reading.md, docs/phone-keys.md): field 10, `subjectId`, is the request a
/// browser grant answers or the API credential a credential grant re-approves. Reading is strict, and a grant of another
/// kind than the one asked for is malformed.
struct GrantFields: Equatable, Sendable {
    let kind: String
    let userId: UUID
    let grantId: UUID
    let keyEpoch: Int64
    let receiverKey: Data
    /// Group names with their epochs, in ascending order of name.
    let groups: [ManifestGroupKey]
    let subjectId: UUID
    let issuedAtMs: Int64
    let expiresAtMs: Int64
    /// `read`, or `write` for a write client's credential grant, whose `receiverKey` is then its Ed25519 signing key.
    var access: String = BrowserGrant.access

    /// The signed body; throws `BrowserGrantRefusal.malformed` when a field rule is broken.
    func body() throws -> Data {
        guard isWellFormed else { throw BrowserGrantRefusal.malformed }
        let list = try CanonWriter.encode { writer in
            for group in groups {
                try writer.addASCII(group.group)
                try writer.add(group.groupEpoch)
            }
        }
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.grantLabel)
            try writer.add(BrowserGrant.version)
            try writer.add(userId)
            try writer.add(grantId)
            try writer.add(kind)
            try writer.add(access)
            try writer.add(keyEpoch)
            try writer.add(receiverKey)
            try writer.add(list)
            try writer.add(subjectId)
            try writer.add(issuedAtMs)
            try writer.add(expiresAtMs)
        }
    }

    /// `canon(body, signature)`. CryptoKit's signatures differ each time; the bytes returned are the grant.
    func signed(by identityKey: Curve25519.Signing.PrivateKey) throws -> Data {
        let body = try body()
        let signature = try identityKey.signature(for: body)
        return try CanonWriter.encode { writer in
            try writer.add(body)
            try writer.add(signature)
        }
    }

    var isWellFormed: Bool {
        let nonZero = { (id: UUID) in id != UUID(uuid: (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)) }
        let names = groups.map(\.group)
        return nonZero(userId) && nonZero(grantId) && nonZero(subjectId)
            && (1 ... BrowserGrant.maxEpoch).contains(keyEpoch) && issuedAtMs >= 1
            && receiverKey.count == 32 && hasValidKey
            && !groups.isEmpty && zip(names, names.dropFirst()).allSatisfy { $0.utf8.lexicographicallyPrecedes($1.utf8) }
            && groups.allSatisfy { VS1TypeGroups.groups.contains($0.group) && (1 ... BrowserGrant.maxEpoch).contains($0.groupEpoch) }
    }

    // A reading grant names an X25519 receiver key; only a credential grant may give write access, naming an Ed25519 key.
    private var hasValidKey: Bool {
        switch access {
        case BrowserGrant.access: PublicKeyRules.isAcceptableX25519(receiverKey)
        case CredentialGrant.writeAccess: kind == CredentialGrant.kind && PublicKeyRules.isAcceptableEd25519(receiverKey)
        default: false
        }
    }

    /// Checks in the shared order: encoding and field rules, account, signature, lifetime, then the clock.
    static func verify(
        _ signed: Data, kind: String, maxLifetimeMs: Int64, userId: UUID, identityKey: Data, nowMs: Int64
    ) throws -> GrantFields {
        let (grant, body, signature) = try parse(signed, kind: kind)
        guard grant.userId == userId else { throw BrowserGrantRefusal.otherAccount }
        guard Ed25519Signature.isValid(signature, of: body, publicKey: identityKey) else { throw BrowserGrantRefusal.badSignature }
        let lifetime = grant.expiresAtMs.subtractingReportingOverflow(grant.issuedAtMs)
        guard !lifetime.overflow, lifetime.partialValue > 0, lifetime.partialValue <= maxLifetimeMs else {
            throw BrowserGrantRefusal.badLifetime
        }
        guard grant.issuedAtMs - BrowserGrant.maxAheadMs <= nowMs else { throw BrowserGrantRefusal.clockAhead }
        guard nowMs < grant.expiresAtMs else { throw BrowserGrantRefusal.expired }
        return grant
    }

    static func parse(_ signed: Data, kind: String) throws -> (GrantFields, Data, Data) {
        do {
            var outer = CanonReader(signed)
            let body = try outer.readField()
            let signature = try outer.readField(length: Ed25519Signature.signatureSize)
            try outer.ensureEnd()
            let grant = try parseBody(body, kind: kind)
            guard try grant.body() == body else { throw BrowserGrantRefusal.malformed }
            return (grant, body, signature)
        } catch let refusal as BrowserGrantRefusal {
            throw refusal
        } catch {
            throw BrowserGrantRefusal.malformed
        }
    }

    private static func parseBody(_ body: Data, kind: String) throws -> GrantFields {
        var reader = CanonReader(body)
        try reader.expect(VS1.name)
        try reader.expect(VS1.grantLabel)
        guard try reader.readInt64() == BrowserGrant.version else { throw BrowserGrantRefusal.unknownVersion }
        let (userId, grantId) = (try reader.readUUID(), try reader.readUUID())
        try reader.expect(kind)
        let access = try reader.readASCII()
        let keyEpoch = try reader.readInt64()
        let receiver = try reader.readField(length: 32)
        var list = CanonReader(try reader.readField())
        var groups: [ManifestGroupKey] = []
        while !list.isAtEnd {
            groups.append(ManifestGroupKey(group: try list.readASCII(), groupEpoch: try list.readInt64(), publicKey: Data()))
        }
        let (subjectId, issued, expires) = (try reader.readUUID(), try reader.readInt64(), try reader.readInt64())
        try reader.ensureEnd()
        return GrantFields(
            kind: kind, userId: userId, grantId: grantId, keyEpoch: keyEpoch, receiverKey: receiver, groups: groups,
            subjectId: subjectId, issuedAtMs: issued, expiresAtMs: expires, access: access)
    }
}
