import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Keys the way a phone that holds them gives them: its own account, the newest manifest's groups.
private struct PhoneKeysForTest: BrowserApprovalKeys {
    let accountId: UUID
    let keyEpoch: Int64 = 3
    let groups: [String: Curve25519.KeyAgreement.PrivateKey]
    let identity: Curve25519.Signing.PrivateKey
    var wrongKeys = false

    var listed: [ManifestGroupKey] {
        groups.keys.sorted().map { ManifestGroupKey(group: $0, groupEpoch: 2, publicKey: groups[$0]!.publicKey.rawRepresentation) }
    }

    func groupKey(_ group: String, epoch: Int64) throws -> Curve25519.KeyAgreement.PrivateKey {
        wrongKeys ? Curve25519.KeyAgreement.PrivateKey() : groups[group]!
    }

    func identityKey() throws -> Curve25519.Signing.PrivateKey { identity }
}

/// The phone's approval: a grant for exactly the QR's key and this phone's own account, and group keys the browser opens
/// with its own key only.
struct BrowserApprovalTests {
    private let browser = Curve25519.KeyAgreement.PrivateKey()
    private let keys = PhoneKeysForTest(
        accountId: UUID(), groups: Dictionary(uniqueKeysWithValues: ["activity", "location", "routes", "vitals"].map { ($0, Curve25519.KeyAgreement.PrivateKey()) }),
        identity: Curve25519.Signing.PrivateKey())
    private let now: Int64 = 1_796_000_000_000

    private func offer(account: UUID? = nil, padding: String = "") throws -> BrowserReaderOffer {
        let key = browser.publicKey.rawRepresentation.base64EncodedString().replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        let user = (account ?? keys.accountId).uuidString.lowercased()
        let text = #"{"v":1,"type":"vs-browser-reader","server":"https://vs.example","account":"\#(user)","request":"\#(UUID().uuidString.lowercased())","key":"\#(key)","secret":"AAAAAAAAAAAAAAAAAAAAAA"}"#
        return try BrowserReaderOffer(parsing: text + padding)
    }

    @Test func groupsComeFromTheNewestManifest_LocationAndRoutesUnticked_AndTheExpiryStaysWithin90Days() {
        var choice = BrowserApprovalChoice.initial(listing: keys.listed)
        #expect(choice.groups == ["activity", "vitals"])
        #expect(choice.days == 30)
        choice.days = 365
        #expect(choice.days == 90)
        choice.days = 0
        #expect(choice.days == 1)
    }

    @Test func approvalSignsForTheQRsKey_AndEveryWrapOpensWithItToTheListedKey() throws {
        let offer = try offer()
        let approval = try BrowserApproval.make(offer: offer, choice: .initial(listing: keys.listed), keys: keys, nowMs: now)

        let grant = try BrowserGrantVerifier.verify(
            approval.signedGrant, userId: keys.accountId, identityKey: keys.identity.publicKey.rawRepresentation, nowMs: now)
        #expect(grant.receiverKey == offer.publicKey)
        #expect(grant.requestId == offer.requestId)
        #expect(grant.keyEpoch == 3)
        #expect(grant.expiresAtMs == now + 30 * 86_400_000)
        #expect(grant.groups.map(\.group) == ["activity", "vitals"])
        #expect(approval.listing.hash == Data(SHA256.hash(data: approval.signedGrant)))
        for wrap in approval.wraps {
            let info = try BrowserGrantWrap.info(
                userId: keys.accountId, wrapId: wrap.wrapId, grantId: grant.grantId, keyEpoch: 3, group: wrap.group, groupEpoch: wrap.groupEpoch)
            let opened = try VS1HPKE.open(HPKESealed(encapsulatedKey: wrap.enc, ciphertext: wrap.ciphertext), with: browser, info: info)
            #expect(opened == keys.groups[wrap.group]!.rawRepresentation)
        }
        let body = try JSONSerialization.jsonObject(with: approval.uploadBody()) as? [String: Any]
        #expect(Set(body?.keys ?? [:].keys) == ["requestId", "secret", "grant", "wraps"])
    }

    @Test func aQRForAnotherAccount_AGroupKeyThatIsNotTheListedOne_OrAGroupNotListed_IsRefused() throws {
        #expect(throws: BrowserReaderOfferError.otherAccount) {
            try BrowserApproval.make(offer: try offer(account: UUID()), choice: .initial(listing: keys.listed), keys: keys, nowMs: now)
        }
        var wrong = keys
        wrong.wrongKeys = true
        #expect(throws: VS1Error.unacceptableKey) {
            try BrowserApproval.make(offer: try offer(), choice: .initial(listing: keys.listed), keys: wrong, nowMs: now)
        }
        #expect(throws: BrowserGrantRefusal.malformed) {
            try BrowserApproval.make(offer: try offer(), choice: BrowserApprovalChoice(groups: ["activity", "weather"]), keys: keys, nowMs: now)
        }
    }

    @Test func aQRTextLongerThanTheCapIsRefusedBeforeParsing() throws {
        _ = try offer(padding: String(repeating: " ", count: 100))
        #expect(throws: BrowserReaderOfferError.malformed) { try offer(padding: String(repeating: " ", count: BrowserReaderOffer.maxTextBytes)) }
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
