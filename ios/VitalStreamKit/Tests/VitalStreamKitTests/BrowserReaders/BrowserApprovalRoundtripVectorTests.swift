import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/browser-approval-roundtrip.json`, for the browser's side: everything the phone sends for one approval
/// opens and verifies with the production code. All its keys are made-up test keys.
struct BrowserApprovalRoundtripVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/browser-approval-roundtrip.json")
    }

    @Test func theGrantVerifiesAndTheManifestListsIt() throws {
        let (user, identity) = (try vector["user_id"].uuid, try vector["identity_public_key"].hex)
        let signed = try vector["grant"].hex
        let grant = try BrowserGrantVerifier.verify(signed, userId: user, identityKey: identity, nowMs: try vector["now_ms"].int64)
        let browser = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["browser_private_key"].hex)
        #expect(grant.receiverKey == browser.publicKey.rawRepresentation)
        #expect(grant.receiverKey == (try vector["browser_public_key"].hex))
        #expect(grant.requestId == (try vector["request_id"].uuid))
        #expect(grant.groups.map(\.group) == ["activity", "vitals"])

        let manifest = try SignedPhoneManifest(parsing: try vector["manifest"].hex)
        #expect(Ed25519Signature.isValid(manifest.signature, of: manifest.body, publicKey: identity))
        #expect(manifest.manifest.userId == user)
        #expect(manifest.manifest.identityKey == identity)
        #expect(manifest.manifest.keyEpoch == grant.keyEpoch)
        #expect(manifest.manifest.grants == [ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signed)))])
    }

    @Test func everyWrapOpensWithTheBrowsersKeyToTheListedGroupKey() throws {
        let user = try vector["user_id"].uuid
        let grant = try BrowserGrantVerifier.parse(try vector["grant"].hex).0
        let manifest = try SignedPhoneManifest(parsing: try vector["manifest"].hex).manifest
        let browser = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["browser_private_key"].hex)
        let (wraps, expected) = (try vector["wraps"].array, try vector["group_private_keys"].array)
        #expect(wraps.count == 2)
        #expect(expected.count == 2)
        for (wrap, key) in zip(wraps, expected) {
            let (group, epoch) = (try wrap["group"].string, try wrap["group_epoch"].int64)
            #expect(group == (try key["group"].string))
            let info = try BrowserGrantWrap.info(
                userId: user, wrapId: try wrap["wrap_id"].uuid, grantId: grant.grantId, keyEpoch: grant.keyEpoch, group: group,
                groupEpoch: epoch)
            let sealed = HPKESealed(encapsulatedKey: try wrap["enc"].hex, ciphertext: try wrap["ciphertext"].hex)
            let opened = try VS1HPKE.open(sealed, with: browser, info: info)
            #expect(opened == (try key["private_key"].hex))
            let publicKey = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: opened).publicKey.rawRepresentation
            #expect(publicKey == (try key["public_key"].hex))
            #expect(manifest.groups.contains(ManifestGroupKey(group: group, groupEpoch: epoch, publicKey: publicKey)))
        }
    }
}
