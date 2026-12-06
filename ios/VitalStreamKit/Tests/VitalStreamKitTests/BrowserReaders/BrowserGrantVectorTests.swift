import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/browser-grant.json` and `vs1/browser-qr.json`, shared with the server and the browser.
struct BrowserGrantVectorTests {
    private let grants: JSON
    private let qr: JSON

    init() throws {
        grants = try VectorFile.load("vs1/browser-grant.json")
        qr = try VectorFile.load("vs1/browser-qr.json")
    }

    @Test func acceptedGrantsVerifyReadBackAndEncodeToTheSignedBody() throws {
        let (user, identity) = (try grants["user_id"].uuid, try grants["identity_public_key"].hex)
        for entry in try grants["accepted"].array {
            let signed = try entry["signed"].hex
            let grant = try BrowserGrantVerifier.verify(signed, userId: user, identityKey: identity, nowMs: try int(entry["now_ms"]))
            let expected = entry["grant"]
            #expect(grant.grantId == (try expected["grant_id"].uuid))
            #expect(grant.receiverKey == (try expected["receiver_public_key"].hex))
            #expect(grant.groups.map(\.group) == (try expected["groups"].array.map { try $0["group"].string }))
            #expect(grant.groups.map(\.groupEpoch) == (try expected["groups"].array.map { try int($0["group_epoch"]) }))
            #expect(grant.expiresAtMs == (try int(expected["expires_at_ms"])))
            #expect(try BrowserGrantVerifier.parse(signed).1 == (try grant.body()))
        }
    }

    @Test func refusedGrantsFailWithTheirReason() throws {
        let identity = try grants["identity_public_key"].hex
        for entry in try grants["refused"].array {
            let (name, reason) = (try entry["name"].string, try #require(BrowserGrantRefusal(rawValue: try entry["reason"].string)))
            let (signed, user, now) = (try entry["signed"].hex, try entry["user_id"].uuid, try int(entry["now_ms"]))
            #expect(throws: reason, "\(name)") {
                try BrowserGrantVerifier.verify(signed, userId: user, identityKey: identity, nowMs: now)
            }
        }
    }

    @Test func acceptedQRCodesReadBackWithTheKeysWords() throws {
        for entry in try qr["accepted"].array {
            let offer = try BrowserReaderOffer(parsing: try entry["payload"].string)
            #expect(offer.server == (try entry["server"].string))
            #expect(offer.accountId == (try entry["account"].uuid))
            #expect(offer.requestId == (try entry["request"].uuid))
            #expect(offer.publicKey == (try entry["key"].hex))
            #expect(offer.secret == (try entry["secret"].hex))
            #expect(try Fingerprint.of(offer.publicKey, role: .browserReader) == (try entry["fingerprint"].hex))
            #expect(try offer.words() == (try entry["words"].array.map { try $0.string }))
        }
    }

    @Test func refusedQRCodesAreRefused() throws {
        let refused = try qr["refused"].array
        #expect(refused.count == 16)
        for entry in refused {
            let (name, payload) = (try entry["name"].string, try entry["payload"].string)
            #expect(throws: BrowserReaderOfferError.malformed, "\(name)") {
                try BrowserReaderOffer(parsing: payload)
            }
        }
    }

    @Test func anOfferForAnotherServerOrAccountIsRefused() throws {
        let entry = try qr["accepted"].array[0]
        let offer = try BrowserReaderOffer(parsing: try entry["payload"].string)
        try offer.requireFor(server: try entry["server"].string, account: try entry["account"].uuid)
        #expect(throws: BrowserReaderOfferError.otherServer) { try offer.requireFor(server: "https://other.example", account: offer.accountId) }
        #expect(throws: BrowserReaderOfferError.otherAccount) { try offer.requireFor(server: offer.server, account: UUID()) }
    }

    private func int(_ json: JSON) throws -> Int64 {
        guard let value = Int64(try json.string) else { throw VectorError.missing }
        return value
    }
}
