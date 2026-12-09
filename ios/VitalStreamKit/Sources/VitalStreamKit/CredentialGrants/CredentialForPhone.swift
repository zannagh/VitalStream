import Foundation

/// An API reader or webhook key as the server lists it for re-approval (`GET /sync/v1/credential-grants`): its receiver key,
/// whose eight words the owner compares with the client tool, the groups a grant must cover, and where it stands.
/// `pausedFor` is `move`, `key-change`, `ended-by-phone` or `new` (made on the web, never approved) while it waits for a grant.
/// A webhook an agent made with a management key names that key in `madeBy`, and `madeByRevoked` says it was revoked since.
public struct CredentialForPhone: Decodable, Equatable, Identifiable, Sendable {
    public let id: UUID
    public let name: String
    /// `reader`, `webhook` or `writer` (a write client, whose `publicKey` is its Ed25519 signing key).
    public let kind: String
    public let groups: [String]
    public let publicKey: Data
    public let webhookUrl: String?
    public let pausedFor: String?
    let pausedAt: String?
    let expiresAt: String
    /// The signed grant the server stores for the key, if any; trusted only once it checks against the phone's manifest.
    let grant: Data?
    /// The management key that made this webhook, if an agent did.
    public let madeBy: String?
    let madeByRevoked: Bool?

    /// Whether the management key that made it was revoked since it was made.
    public var makerRevoked: Bool { madeByRevoked ?? false }

    /// Whether it waits for the phone's grant.
    public var isWaiting: Bool { pausedAt != nil }

    /// When it stops reading, and when a grant for it ends at the latest.
    public var expiresAtDate: Date? { Self.date(expiresAt) }

    /// When the pause began; a webhook stops 7 days after it.
    public var pausedAtDate: Date? { pausedAt.flatMap(Self.date) }

    /// Whether it is a write client: approved with a write grant, no group key wrapped for it.
    public var isWriter: Bool { kind == "writer" }

    /// The key's eight words: a receiver key's under `api-receiver`, a writer's signing key's under `api-signer`, so one
    /// kind of key never passes for the other.
    public func words() throws -> [String] {
        try FingerprintWords.words(for: Fingerprint.of(publicKey, role: isWriter ? .apiSigner : .apiReceiver))
    }

    static func date(_ text: String) -> Date? {
        let plain = ISO8601DateFormatter()
        let fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return fractional.date(from: text) ?? plain.date(from: text)
    }
}
