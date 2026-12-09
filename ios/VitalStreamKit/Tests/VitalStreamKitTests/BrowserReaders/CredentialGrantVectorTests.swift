import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/credential-grant.json`: the grant the phone signs to re-approve an API key or webhook, and the receiver
/// key's eight words, shared with the server.
struct CredentialGrantVectorTests {
    private let vectors: JSON

    init() throws {
        vectors = try VectorFile.load("vs1/credential-grant.json")
    }

    @Test func acceptedGrantsVerifyReadBack_AndAreNoBrowserGrants() throws {
        let (user, identity) = (try vectors["user_id"].uuid, try vectors["identity_public_key"].hex)
        for entry in try vectors["accepted"].array {
            let (signed, now) = (try entry["signed"].hex, try int(entry["now_ms"]))
            let grant = try CredentialGrant.verify(signed, userId: user, identityKey: identity, nowMs: now)
            let expected = entry["grant"]
            #expect(grant.grantId == (try expected["grant_id"].uuid))
            #expect(grant.credentialId == (try expected["credential_id"].uuid))
            #expect(grant.keyEpoch == (try int(expected["key_epoch"])))
            #expect(grant.receiverKey == (try expected["receiver_public_key"].hex))
            #expect(grant.groups.map(\.group) == (try expected["groups"].array.map { try $0["group"].string }))
            #expect(grant.groups.map(\.groupEpoch) == (try expected["groups"].array.map { try int($0["group_epoch"]) }))
            #expect(grant.expiresAtMs == (try int(expected["expires_at_ms"])))
            #expect(grant.access == (try expected["access"].string))
            #expect(try GrantFields.parse(signed, kind: CredentialGrant.kind).1 == (try grant.fields.body()))
            #expect(throws: BrowserGrantRefusal.malformed) {
                try BrowserGrantVerifier.verify(signed, userId: user, identityKey: identity, nowMs: now)
            }
        }
    }

    @Test func refusedGrantsFailWithTheirReason() throws {
        let identity = try vectors["identity_public_key"].hex
        for entry in try vectors["refused"].array {
            let (name, reason) = (try entry["name"].string, try #require(BrowserGrantRefusal(rawValue: try entry["reason"].string)))
            let (signed, user, now) = (try entry["signed"].hex, try entry["user_id"].uuid, try int(entry["now_ms"]))
            #expect(throws: reason, "\(name)") {
                try CredentialGrant.verify(signed, userId: user, identityKey: identity, nowMs: now)
            }
        }
    }

    @Test func theReceiverKeyHasThePublishedWords() throws {
        let key = try vectors["receiver_public_key"].hex
        #expect(try Fingerprint.of(key, role: .apiReceiver) == (try vectors["receiver_fingerprint"].hex))
        #expect(try FingerprintWords.words(for: Fingerprint.of(key, role: .apiReceiver)) == (try vectors["receiver_words"].array.map { try $0.string }))
    }

    private func int(_ json: JSON) throws -> Int64 {
        guard let value = Int64(try json.string) else { throw VectorError.missing }
        return value
    }
}
