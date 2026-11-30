import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/manifest.json`: keys and fingerprints, the six signed manifests, and all pin and first-use checks.
struct ManifestVectorTests {
    private let vector: JSON
    private let now: Date

    init() throws {
        vector = try VectorFile.load("vs1/manifest.json")
        now = Date(timeIntervalSince1970: TimeInterval(try vector["now_unix"].int64))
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

    @Test func everyCheckHasTheExpectedOutcome() throws {
        let checks = try vector["checks"].array
        #expect(checks.count == 47)
        for check in checks {
            let name = try check["name"].string
            let expected = try check["expect"].string
            let outcome = try? run(check)
            switch expected {
            case "ok":
                #expect(outcome == .accepted, "\(name)")
            case "rotated":
                #expect(outcome == .identityRotated, "\(name)")
            case "confirm":
                #expect(outcome == .needsConfirmation, "\(name)")
            default:
                #expect(outcome == nil, "\(name)")
            }
        }
    }

    @Test func refusalsNameTheRule() throws {
        let checks = try vector["checks"].array
        let byName = Dictionary(uniqueKeysWithValues: try checks.map { (try $0["name"].string, $0) })
        let cases: [(String, ManifestRefusal)] = [
            ("counter rollback", .rollback),
            ("new identity key without cross-signature (reset)", .brokenChain),
            ("flipped signature bit", .badSignature),
            ("non-canonical signature (s + L)", .badSignature),
            ("cross-signature made by the new key", .badCrossSignature),
            ("pin of another user", .wrongUser),
            ("counter more than one day ahead of the clock", .counterAhead),
            ("trailing byte", .malformed),
            ("first use, other identity key", .fingerprintMismatch),
        ]
        for (name, refusal) in cases {
            let check = try #require(byName[name])
            #expect(throws: refusal, "\(name)") { try run(check) }
        }
    }

    @Test func aRotationReturnsTheNextPin() throws {
        let check = try vector["checks"].array.first { try $0["expect"].string == "rotated" }
        let rotated = try #require(check)
        let result = try ManifestVerifier.verify(try rotated["signed"].hex, against: try pin(rotated["pin"]), now: now)
        #expect(result.pin.identityKey == result.manifest.identityKey)
        #expect(result.pin.keyEpoch == result.manifest.keyEpoch)
        #expect(result.pin.manifestHash == Data(SHA256.hash(data: try rotated["signed"].hex)))
    }

    /// A pin at the largest key epoch (a hostile server could have signed one) refuses a rotation instead of trapping.
    @Test func aPinAtTheLargestEpochRefusesARotation() throws {
        let check = try vector["checks"].array.first { try $0["expect"].string == "rotated" }
        let rotated = try #require(check)
        let real = try pin(rotated["pin"])
        let extreme = ManifestPin(userId: real.userId, identityKey: real.identityKey, keyEpoch: .max,
                                  counter: real.counter, manifestHash: real.manifestHash)
        #expect(throws: ManifestRefusal.brokenChain) {
            try ManifestVerifier.verify(try rotated["signed"].hex, against: extreme, now: now)
        }
    }

    private func run(_ check: JSON) throws -> ManifestOutcome {
        let signed = try check["signed"].hex
        if !check["first_use"].isNull {
            let first = check["first_use"]
            return try ManifestVerifier.verifyFirstUse(
                signed, userId: try first["user_id"].uuid, identityFingerprint: try first["identity_fingerprint"].hex,
                queueSigningFingerprint: try first["queue_signing_fingerprint"].hex, now: now
            ).outcome
        }
        return try ManifestVerifier.verify(signed, against: try pin(check["pin"]), now: now).outcome
    }

    private func pin(_ json: JSON) throws -> ManifestPin {
        ManifestPin(userId: try json["user_id"].uuid, identityKey: try json["identity_public_key"].hex,
                    keyEpoch: try json["key_epoch"].int64, counter: try json["counter"].int64,
                    manifestHash: try json["manifest_hash"].hex)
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
