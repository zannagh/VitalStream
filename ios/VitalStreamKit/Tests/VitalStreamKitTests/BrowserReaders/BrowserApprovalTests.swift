import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's approval: a grant for exactly the QR's key, and group keys the browser opens with its own key only.
struct BrowserApprovalTests {
    private let browser = Curve25519.KeyAgreement.PrivateKey()
    private let identity = Curve25519.Signing.PrivateKey()
    private let groupKeys = Dictionary(uniqueKeysWithValues: ["activity", "location", "routes", "vitals"].map { ($0, Curve25519.KeyAgreement.PrivateKey()) })
    private let user = UUID()
    private let now: Int64 = 1_796_000_000_000

    private var listed: [ManifestGroupKey] {
        groupKeys.keys.sorted().map { ManifestGroupKey(group: $0, groupEpoch: 2, publicKey: groupKeys[$0]!.publicKey.rawRepresentation) }
    }

    private func offer() throws -> BrowserReaderOffer {
        let key = browser.publicKey.rawRepresentation.base64EncodedString().replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        let text = #"{"v":1,"type":"vs-browser-reader","server":"https://vs.example","account":"\#(user.uuidString.lowercased())","request":"\#(UUID().uuidString.lowercased())","key":"\#(key)","secret":"AAAAAAAAAAAAAAAAAAAAAA"}"#
        return try BrowserReaderOffer(parsing: text)
    }

    @Test func locationAndRoutesStartUnticked_AndTheExpiryStaysWithin90Days() {
        var choice = BrowserApprovalChoice.initial(listing: listed)
        #expect(choice.groups == ["activity", "vitals"])
        #expect(choice.days == 30)
        choice.days = 365
        #expect(choice.days == 90)
        choice.days = 0
        #expect(choice.days == 1)
    }

    @Test func approvalSignsForTheQRsKey_AndEveryWrapOpensWithItToTheListedKey() throws {
        let offer = try offer()
        let approval = try BrowserApproval.make(
            offer: offer, choice: .initial(listing: listed), keyEpoch: 3, listed: listed,
            groupKey: { group, _ in groupKeys[group]! }, identityKey: identity, nowMs: now)

        let grant = try BrowserGrantVerifier.verify(approval.signedGrant, userId: user, identityKey: identity.publicKey.rawRepresentation, nowMs: now)
        #expect(grant.receiverKey == offer.publicKey)
        #expect(grant.requestId == offer.requestId)
        #expect(grant.expiresAtMs == now + 30 * 86_400_000)
        #expect(grant.groups.map(\.group) == ["activity", "vitals"])
        #expect(approval.listing.hash == Data(SHA256.hash(data: approval.signedGrant)))
        for wrap in approval.wraps {
            let info = try BrowserGrantWrap.info(
                userId: user, wrapId: wrap.wrapId, grantId: grant.grantId, keyEpoch: 3, group: wrap.group, groupEpoch: wrap.groupEpoch)
            let opened = try VS1HPKE.open(HPKESealed(encapsulatedKey: wrap.enc, ciphertext: wrap.ciphertext), with: browser, info: info)
            #expect(opened == groupKeys[wrap.group]!.rawRepresentation)
        }
        let body = try JSONSerialization.jsonObject(with: approval.uploadBody()) as? [String: Any]
        #expect(Set(body?.keys ?? [:].keys) == ["requestId", "secret", "grant", "wraps"])
    }

    @Test func aGroupKeyThatIsNotTheListedOne_OrAGroupNotListed_IsRefused() throws {
        let offer = try offer()
        #expect(throws: VS1Error.unacceptableKey) {
            try BrowserApproval.make(
                offer: offer, choice: .initial(listing: listed), keyEpoch: 3, listed: listed,
                groupKey: { _, _ in Curve25519.KeyAgreement.PrivateKey() }, identityKey: identity, nowMs: now)
        }
        #expect(throws: BrowserGrantRefusal.malformed) {
            try BrowserApproval.make(
                offer: offer, choice: BrowserApprovalChoice(groups: ["activity", "weather"]), keyEpoch: 3, listed: listed,
                groupKey: { group, _ in groupKeys[group]! }, identityKey: identity, nowMs: now)
        }
    }

    @Test func listingStates() throws {
        let json = #"[{"id":"\#(UUID())","groups":["activity"],"createdAt":"2026-12-01T00:00:00Z","expiresAt":"2026-12-10T00:00:00.5Z","lastUsedAt":null,"stoppedAt":null}]"#
        let rows = try ServerJSON.decoder().decode([BrowserReaderListing].self, from: Data(json.utf8))
        let row = try #require(rows.first)
        let date = { (text: String) in try Date.ISO8601FormatStyle().parse(text) }
        #expect(row.state(at: try date("2026-12-01T00:00:00Z")) == .reading)
        #expect(row.state(at: try date("2026-12-05T00:00:00Z")) == .endingSoon)
        #expect(row.state(at: try date("2026-12-11T00:00:00Z")) == .expired)
    }
}
