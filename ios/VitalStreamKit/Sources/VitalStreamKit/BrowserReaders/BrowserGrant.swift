import CryptoKit
import Foundation

/// A grant the identity key signs for one browser key: read only, the listed groups at their epochs, for one approval
/// request, at most 90 days (`docs/web-reading.md`, vector `vs1/browser-grant.json`). The manifest lists its id with the
/// SHA-256 of the signed bytes.
public struct BrowserGrant: Equatable, Sendable {
    public static let version: Int64 = 2
    public static let kind = "browser"
    public static let access = "read"
    public static let maxLifetimeMs: Int64 = 90 * 86_400_000
    public static let maxAheadMs: Int64 = 86_400_000
    public static let maxEpoch: Int64 = (1 << 53) - 1

    public let userId: UUID
    public let grantId: UUID
    public let keyEpoch: Int64
    public let receiverKey: Data
    /// Group names with their epochs, in ascending order of name.
    public let groups: [ManifestGroupKey]
    public let requestId: UUID
    public let issuedAtMs: Int64
    public let expiresAtMs: Int64

    public init(
        userId: UUID, grantId: UUID, keyEpoch: Int64, receiverKey: Data, groups: [ManifestGroupKey],
        requestId: UUID, issuedAtMs: Int64, expiresAtMs: Int64
    ) {
        (self.userId, self.grantId, self.keyEpoch, self.receiverKey) = (userId, grantId, keyEpoch, receiverKey)
        (self.groups, self.requestId, self.issuedAtMs, self.expiresAtMs) = (groups, requestId, issuedAtMs, expiresAtMs)
    }

    var fields: GrantFields {
        GrantFields(
            kind: Self.kind, userId: userId, grantId: grantId, keyEpoch: keyEpoch, receiverKey: receiverKey, groups: groups,
            subjectId: requestId, issuedAtMs: issuedAtMs, expiresAtMs: expiresAtMs)
    }

    init(_ fields: GrantFields) {
        self.init(
            userId: fields.userId, grantId: fields.grantId, keyEpoch: fields.keyEpoch, receiverKey: fields.receiverKey,
            groups: fields.groups, requestId: fields.subjectId, issuedAtMs: fields.issuedAtMs, expiresAtMs: fields.expiresAtMs)
    }

    /// The signed body; throws `BrowserGrantRefusal.malformed` when a field rule is broken.
    func body() throws -> Data {
        try fields.body()
    }

    /// `canon(body, signature)`. CryptoKit's signatures differ each time; the bytes returned are the grant.
    public func signed(by identityKey: Curve25519.Signing.PrivateKey) throws -> Data {
        try fields.signed(by: identityKey)
    }

    var isWellFormed: Bool {
        fields.isWellFormed
    }
}
