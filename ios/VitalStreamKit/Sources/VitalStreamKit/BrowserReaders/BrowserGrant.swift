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
            try writer.add(Self.version)
            try writer.add(userId)
            try writer.add(grantId)
            try writer.add(Self.kind)
            try writer.add(Self.access)
            try writer.add(keyEpoch)
            try writer.add(receiverKey)
            try writer.add(list)
            try writer.add(requestId)
            try writer.add(issuedAtMs)
            try writer.add(expiresAtMs)
        }
    }

    /// `canon(body, signature)`. CryptoKit's signatures differ each time; the bytes returned are the grant.
    public func signed(by identityKey: Curve25519.Signing.PrivateKey) throws -> Data {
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
        return nonZero(userId) && nonZero(grantId) && nonZero(requestId)
            && (1 ... Self.maxEpoch).contains(keyEpoch) && issuedAtMs >= 1
            && receiverKey.count == 32 && PublicKeyRules.isAcceptableX25519(receiverKey)
            && !groups.isEmpty && zip(names, names.dropFirst()).allSatisfy { $0.utf8.lexicographicallyPrecedes($1.utf8) }
            && groups.allSatisfy { VS1TypeGroups.groups.contains($0.group) && (1 ... Self.maxEpoch).contains($0.groupEpoch) }
    }
}
