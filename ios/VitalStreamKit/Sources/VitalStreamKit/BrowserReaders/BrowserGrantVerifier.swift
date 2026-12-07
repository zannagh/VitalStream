import Foundation

/// Reads a signed browser grant strictly and checks it as the server and the browser do: encoding and field rules,
/// account, identity key signature, lifetime, then the clock. The phone lists its own grants with it.
public enum BrowserGrantVerifier {
    public static func verify(_ signed: Data, userId: UUID, identityKey: Data, nowMs: Int64) throws -> BrowserGrant {
        BrowserGrant(try GrantFields.verify(
            signed, kind: BrowserGrant.kind, maxLifetimeMs: BrowserGrant.maxLifetimeMs, userId: userId, identityKey: identityKey,
            nowMs: nowMs))
    }

    static func parse(_ signed: Data) throws -> (BrowserGrant, Data, Data) {
        let (fields, body, signature) = try GrantFields.parse(signed, kind: BrowserGrant.kind)
        return (BrowserGrant(fields), body, signature)
    }
}
