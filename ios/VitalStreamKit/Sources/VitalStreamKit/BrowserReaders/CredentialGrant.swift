import CryptoKit
import Foundation

/// The phone's re-approval of an API reader or webhook key on the phone that holds the account's keys (docs/phone-keys.md, vector
/// `vs1/credential-grant.json`): a browser grant's layout with kind `credential` and the credential's id in field 10, at most
/// 366 days. The manifest lists its id with the SHA-256 of the signed bytes.
public struct CredentialGrant: Equatable, Sendable {
    public static let kind = "credential"
    public static let maxLifetimeMs: Int64 = 366 * 86_400_000
    /// A write client's grant: `receiverKey` is its Ed25519 signing key and no group key is wrapped for it.
    public static let writeAccess = "write"

    let fields: GrantFields

    public var userId: UUID { fields.userId }
    public var grantId: UUID { fields.grantId }
    public var keyEpoch: Int64 { fields.keyEpoch }
    public var receiverKey: Data { fields.receiverKey }
    public var groups: [ManifestGroupKey] { fields.groups }
    public var credentialId: UUID { fields.subjectId }
    public var issuedAtMs: Int64 { fields.issuedAtMs }
    public var expiresAtMs: Int64 { fields.expiresAtMs }
    public var access: String { fields.access }
    public var isWrite: Bool { fields.access == Self.writeAccess }

    public init(
        userId: UUID, grantId: UUID, keyEpoch: Int64, receiverKey: Data, groups: [ManifestGroupKey],
        credentialId: UUID, issuedAtMs: Int64, expiresAtMs: Int64, access: String = BrowserGrant.access
    ) {
        fields = GrantFields(
            kind: Self.kind, userId: userId, grantId: grantId, keyEpoch: keyEpoch, receiverKey: receiverKey, groups: groups,
            subjectId: credentialId, issuedAtMs: issuedAtMs, expiresAtMs: expiresAtMs, access: access)
    }

    init(_ fields: GrantFields) {
        self.fields = fields
    }

    /// `canon(body, signature)`; throws `BrowserGrantRefusal.malformed` when a field rule is broken.
    public func signed(by identityKey: Curve25519.Signing.PrivateKey) throws -> Data {
        try fields.signed(by: identityKey)
    }

    /// Reads and checks a signed credential grant in the order of browser grants.
    public static func verify(_ signed: Data, userId: UUID, identityKey: Data, nowMs: Int64) throws -> CredentialGrant {
        CredentialGrant(try GrantFields.verify(
            signed, kind: kind, maxLifetimeMs: maxLifetimeMs, userId: userId, identityKey: identityKey, nowMs: nowMs))
    }
}
