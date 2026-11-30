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

    @Test func everyAcceptedCheckHasTheExpectedOutcome() throws {
        let checks = try vector["checks"].array.filter { try $0["expect"].string != "fail" }
        #expect(checks.count == 10)
        let outcomes: [String: ManifestOutcome] = ["ok": .accepted, "rotated": .identityRotated, "confirm": .needsConfirmation]
        for check in checks {
            let name = try check["name"].string
            let expected = try #require(outcomes[try check["expect"].string])
            #expect(try run(check) == expected, "\(name)")
        }
    }

    /// Every fail case is refused with the rule from `ManifestRefusalTable`, and the table covers exactly these cases.
    @Test func everyFailCaseIsRefusedForItsRule() throws {
        let checks = try vector["checks"].array.filter { try $0["expect"].string == "fail" }
        #expect(checks.count == 37)
        let names = Set(try checks.map { try $0["name"].string })
        #expect(names == Set(ManifestRefusalTable.expected.keys))
        for check in checks {
            let name = try check["name"].string
            let refusal = try #require(ManifestRefusalTable.expected[name])
            #expect(throws: refusal, "\(name)") { try run(check) }
        }
    }

    @Test func aRotationReturnsTheNextPin() throws {
        let check = try vector["checks"].array.first { try $0["expect"].string == "rotated" }
        let rotated = try #require(check)
        let result = try ManifestVerifier.verify(try rotated["signed"].hex, against: try pin(rotated["pin"]), now: now)
        let next = try #require(result.pin)
        #expect(result.pendingPin == nil)
        #expect(next.identityKey == result.manifest.identityKey)
        #expect(next.keyEpoch == result.manifest.keyEpoch)
        #expect(next.manifestHash == Data(SHA256.hash(data: try rotated["signed"].hex)))
    }

    /// A for-cause rotation gives no pin to store, only a pending one that the owner's confirmation releases.
    @Test func aForCauseRotationHoldsItsPinBack() throws {
        let check = try vector["checks"].array.first { try $0["expect"].string == "confirm" }
        let confirm = try #require(check)
        let result = try ManifestVerifier.verify(try confirm["signed"].hex, against: try pin(confirm["pin"]), now: now)
        #expect(result.outcome == .needsConfirmation)
        #expect(result.pin == nil)
        let pending = try #require(result.pendingPin)
        #expect(try pending.identityFingerprint() == (try Fingerprint.of(result.manifest.identityKey, role: .identity)))
        let confirmed = pending.confirmedByOwner()
        #expect(confirmed.identityKey == result.manifest.identityKey)
        #expect(confirmed.keyEpoch == result.manifest.keyEpoch)
    }

    @Test func acceptedManifestsHaveNoPendingPin() throws {
        for check in try vector["checks"].array where try check["expect"].string == "ok" && check["first_use"].isNull {
            let result = try ManifestVerifier.verify(try check["signed"].hex, against: try pin(check["pin"]), now: now)
            #expect(result.pin != nil)
            #expect(result.pendingPin == nil)
        }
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
