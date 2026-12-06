import Foundation

/// Reads a signed browser grant strictly and checks it as the server and the browser do: encoding and field rules,
/// account, identity key signature, lifetime, then the clock. The phone lists its own grants with it.
public enum BrowserGrantVerifier {
    public static func verify(_ signed: Data, userId: UUID, identityKey: Data, nowMs: Int64) throws -> BrowserGrant {
        let (grant, body, signature) = try parse(signed)
        guard grant.userId == userId else { throw BrowserGrantRefusal.otherAccount }
        guard Ed25519Signature.isValid(signature, of: body, publicKey: identityKey) else { throw BrowserGrantRefusal.badSignature }
        let lifetime = grant.expiresAtMs.subtractingReportingOverflow(grant.issuedAtMs)
        guard !lifetime.overflow, lifetime.partialValue > 0, lifetime.partialValue <= BrowserGrant.maxLifetimeMs else {
            throw BrowserGrantRefusal.badLifetime
        }
        guard grant.issuedAtMs - BrowserGrant.maxAheadMs <= nowMs else { throw BrowserGrantRefusal.clockAhead }
        guard nowMs < grant.expiresAtMs else { throw BrowserGrantRefusal.expired }
        return grant
    }

    static func parse(_ signed: Data) throws -> (BrowserGrant, Data, Data) {
        do {
            var outer = CanonReader(signed)
            let body = try outer.readField()
            let signature = try outer.readField(length: Ed25519Signature.signatureSize)
            try outer.ensureEnd()
            let grant = try parseBody(body)
            guard try grant.body() == body else { throw BrowserGrantRefusal.malformed }
            return (grant, body, signature)
        } catch let refusal as BrowserGrantRefusal {
            throw refusal
        } catch {
            throw BrowserGrantRefusal.malformed
        }
    }

    private static func parseBody(_ body: Data) throws -> BrowserGrant {
        var reader = CanonReader(body)
        try reader.expect(VS1.name)
        try reader.expect(VS1.grantLabel)
        guard try reader.readInt64() == BrowserGrant.version else { throw BrowserGrantRefusal.unknownVersion }
        let (userId, grantId) = (try reader.readUUID(), try reader.readUUID())
        try reader.expect(BrowserGrant.kind)
        try reader.expect(BrowserGrant.access)
        let keyEpoch = try reader.readInt64()
        let receiver = try reader.readField(length: 32)
        var list = CanonReader(try reader.readField())
        var groups: [ManifestGroupKey] = []
        while !list.isAtEnd {
            groups.append(ManifestGroupKey(group: try list.readASCII(), groupEpoch: try list.readInt64(), publicKey: Data()))
        }
        let (requestId, issued, expires) = (try reader.readUUID(), try reader.readInt64(), try reader.readInt64())
        try reader.ensureEnd()
        return BrowserGrant(
            userId: userId, grantId: grantId, keyEpoch: keyEpoch, receiverKey: receiver, groups: groups,
            requestId: requestId, issuedAtMs: issued, expiresAtMs: expires)
    }
}
