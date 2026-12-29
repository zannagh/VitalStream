import CryptoKit
import Foundation

/// The phone's answer to a browser's QR, after Face ID: a signed grant for exactly the browser key in the QR and the
/// chosen groups at the epochs the newest manifest lists, and each group key sealed to that browser key. The manifest
/// entry (`listing`) goes into the next change 0 manifest, which the phone sends before the grant.
public struct BrowserApproval: Sendable {
    public let offer: BrowserReaderOffer
    public let grant: BrowserGrant
    public let signedGrant: Data
    public let wraps: [BrowserGrantWrap]

    /// The manifest's entry for this grant.
    public var listing: ManifestGrant {
        ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signedGrant)))
    }

    /// Builds and signs the approval. The QR must name this phone's own account, and each group key must belong to the
    /// public key the newest manifest lists for it.
    public static func make(
        offer: BrowserReaderOffer, choice: BrowserApprovalChoice, keys: any BrowserApprovalKeys, nowMs: Int64,
        expiresAtMs: Int64? = nil
    ) throws -> BrowserApproval {
        guard offer.accountId == keys.accountId else { throw BrowserReaderOfferError.otherAccount }
        let (keyEpoch, listed) = (keys.keyEpoch, keys.listed)
        let chosen = listed.filter { choice.groups.contains($0.group) }.sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) }
        guard !chosen.isEmpty, chosen.count == choice.groups.count else { throw BrowserGrantRefusal.malformed }
        let (latest, overflow) = nowMs.addingReportingOverflow(Int64(choice.days) * 86_400_000)
        let end = expiresAtMs ?? latest
        guard !overflow, nowMs >= 1, end > nowMs, end <= latest else { throw BrowserGrantRefusal.badLifetime }
        let grant = BrowserGrant(
            userId: offer.accountId, grantId: UUID(), keyEpoch: keyEpoch, receiverKey: offer.publicKey,
            groups: chosen.map { ManifestGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: Data()) },
            requestId: offer.requestId, issuedAtMs: nowMs, expiresAtMs: end)
        let wraps = try chosen.map { listedKey in
            let key = try keys.groupKey(listedKey.group, epoch: listedKey.groupEpoch)
            guard key.publicKey.rawRepresentation == listedKey.publicKey else { throw VS1Error.unacceptableKey }
            return try BrowserGrantWrap.seal(key, for: grant, group: listedKey.group, groupEpoch: listedKey.groupEpoch)
        }
        return BrowserApproval(offer: offer, grant: grant, signedGrant: try grant.signed(by: try keys.identityKey()), wraps: wraps)
    }

    /// The body of `POST /sync/v1/browser-grants`: the QR's secret proves the phone scanned it.
    public func uploadBody() throws -> Data {
        try JSONEncoder().encode(Upload(requestId: offer.requestId, secret: offer.secret, grant: signedGrant, wraps: wraps))
    }

    struct Upload: Codable {
        let requestId: UUID
        let secret: Data
        let grant: Data
        let wraps: [BrowserGrantWrap]
    }
}
