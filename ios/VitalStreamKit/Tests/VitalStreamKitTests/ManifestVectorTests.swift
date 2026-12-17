import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/manifest.json`: keys and fingerprints, and the six signed manifests (the pin and first-use checks of
/// the server-keyed phone are no longer run: no server makes a manifest).
struct ManifestVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/manifest.json")
    }

    @Test func keysAndFingerprintsMatch() throws {
        let keys = vector["keys"]
        #expect(keys.keys.count == 5)
        for name in keys.keys {
            let key = keys[name]
            let signing = try Curve25519.Signing.PrivateKey(rawRepresentation: try key["seed"].hex)
            #expect(signing.publicKey.rawRepresentation == (try key["public_key"].hex), "\(name)")
            let role: KeyRole = name.hasPrefix("ik") ? .identity : .queueSigning
            #expect(try Fingerprint.of(try key["public_key"].hex, role: role) == (try key["fingerprint"].hex), "\(name)")
        }
    }

    @Test func everyManifestDecodesToItsFields() throws {
        let manifests = try vector["manifests"].array
        #expect(manifests.count == 6)
        for item in manifests {
            let name = try item["name"].string
            let parsed = try SignedManifest(parsing: try item["signed"].hex).manifest
            #expect(parsed == (try expected(item)), "\(name)")
        }
    }

    private func expected(_ item: JSON) throws -> KeyManifest {
        let keys = vector["keys"]
        let previous = item["previous_identity"]
        return KeyManifest(
            userId: try item["user_id"].uuid,
            keyEpoch: try item["key_epoch"].int64,
            counter: try item["counter"].int64,
            identityKey: try keys[try item["identity"].string]["public_key"].hex,
            queueSigningKey: try keys[try item["queue_signing"].string]["public_key"].hex,
            groups: try item["groups"].array.map { group in
                ManifestGroupKey(group: try group["group"].string, groupEpoch: try group["group_epoch"].int64,
                                 publicKey: try group["public_key"].hex)
            },
            previousIdentityKey: previous.isNull ? nil : try keys[try previous.string]["public_key"].hex,
            previousIdentitySignature: item["previous_identity_signature"].isNull
                ? nil : try item["previous_identity_signature"].hex,
            forCause: try item["for_cause"].bool
        )
    }
}
