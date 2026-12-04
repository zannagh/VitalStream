import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/phone-manifest.json`, shared with the server.
struct PhoneManifestVectorTests {
    private let vector: JSON
    private let now: Date

    init() throws {
        vector = try VectorFile.load("vs1/phone-manifest.json")
        now = Date(timeIntervalSince1970: TimeInterval(try vector["now_unix"].int64))
    }

    /// CryptoKit signs with fresh randomness, so the published signature cannot be reproduced: the bytes that are signed
    /// must match and the published signature must verify.
    @Test func manifestsReadAsPublishedAndEncodeToTheSameBody() throws {
        let manifests = try vector["manifests"].array
        #expect(manifests.count == 4)
        for item in manifests {
            let parsed = try SignedPhoneManifest(parsing: try item["signed"].hex)
            var expected = try manifest(item)
            expected.previousIdentityKey = parsed.manifest.previousIdentityKey
            expected.previousIdentitySignature = parsed.manifest.previousIdentitySignature
            #expect(parsed.manifest == expected)
            #expect(try expected.body() == parsed.body)
            #expect(Ed25519Signature.isValid(parsed.signature, of: parsed.body, publicKey: expected.identityKey))
        }
    }

    /// The published manifests m1, m2 and m3, signed in order, and the handover.
    @Test func theSignerMakesThePublishedManifests() throws {
        let items = try vector["manifests"].array
        let first = try manifest(items[0])
        let slots = FakeManifestSlots([first.userId: PhoneManifestSlot(base: .newAccount, unconfirmed: nil)])
        var previousHash = Data()
        for item in items.prefix(3) {
            let wanted = try manifest(item, previousHash: previousHash)
            let signed = try sign(item, wanted, slots)
            try PhoneManifestSigner.confirm(signed, userId: wanted.userId, slots: slots, now: now)
            previousHash = Data(SHA256.hash(data: signed))
        }
        let check = try #require(try vector["checks"].array.first { try $0["name"].string == "handover from server keys" })
        let old = check["v1_pin"]
        let base = PhoneManifestBase.serverKeys(signed: try old["signed"].hex, pin: try oldPin(old))
        let moving = FakeManifestSlots([first.userId: PhoneManifestSlot(base: base, unconfirmed: nil)])
        #expect(throws: (any Error).self) { try sign(items[0], first, moving) }
        _ = try sign(items[3], try manifest(items[3]), moving)
    }

    private func sign(_ item: JSON, _ wanted: PhoneManifest, _ slots: FakeManifestSlots) throws -> Data {
        let seed = try item["previous_identity_seed"].hex
        return try PhoneManifestSigner.sign(
            wanted, identityKey: try .init(rawRepresentation: try item["identity_seed"].hex),
            previousIdentityKey: seed.isEmpty ? nil : try .init(rawRepresentation: seed), slots: slots, now: now)
    }

    @Test func everyCheckHasThePublishedResult() throws {
        let outcomes: [String: ManifestOutcome] = ["ok": .accepted, "rotated": .identityRotated, "confirm": .needsConfirmation]
        let checks = try vector["checks"].array
        #expect(checks.count == 142)
        for check in checks {
            let name = try check["name"].string
            let expect = try check["expect"].string
            if let outcome = outcomes[expect] {
                let result = try run(check)
                #expect(result.outcome == outcome, "\(name)")
                let pin = try #require(result.pin ?? result.pendingPin?.confirmedByOwner())
                #expect(pin == (try self.pin(check["next_pin"])), "\(name)")
                #expect((result.pin == nil) == (outcome == .needsConfirmation), "\(name)")
            } else {
                let refusal = try #require(PhoneManifestRefusal(rawValue: expect), "\(name)")
                #expect(throws: refusal, "\(name)") { try run(check) }
            }
        }
    }

    @Test func theOldVerifierRefusesTheNewFormat() throws {
        let signed = try vector["manifests"].array[0]["signed"].hex
        #expect(throws: ManifestRefusal.malformed) { try SignedManifest(parsing: signed) }
    }

    @Test func aPinAtTheLargestCounterRefusesInsteadOfTrapping() throws {
        let check = try #require(try vector["checks"].array.first { try $0["name"].string == "next manifest" })
        let real = try pin(check["pin"])
        let extreme = PhoneManifestPin(userId: real.userId, identityKey: real.identityKey, keyEpoch: .max, counter: .max,
                                       signedAtMs: real.signedAtMs, manifestHash: real.manifestHash, phone: real.phone,
                                       groups: real.groups, usedKeys: real.usedKeys)
        #expect(throws: PhoneManifestRefusal.rollback) {
            try PhoneManifestVerifier.verify(try check["signed"].hex, against: extreme, now: now)
        }
    }

    private func run(_ check: JSON) throws -> PhoneManifestCheck {
        let signed = try check["signed"].hex
        let first = check["first_use"]
        if !first.isNull {
            return try PhoneManifestVerifier.verifyFirstUse(signed, PhoneManifestFirstUse(
                userId: try first["user_id"].uuid, identityFingerprint: try first["identity_fingerprint"].hex,
                minKeyEpoch: try first["min_key_epoch"].int64, minCounter: try first["min_counter"].int64), now: now)
        }
        let old = check["v1_pin"]
        if !old.isNull {
            return try PhoneManifestVerifier.verifyHandover(signed, oldSigned: try old["signed"].hex, oldPin: try oldPin(old), now: now)
        }
        return try PhoneManifestVerifier.verify(signed, against: try pin(check["pin"]), now: now)
    }

    private func oldPin(_ json: JSON) throws -> ManifestPin {
        ManifestPin(userId: try json["user_id"].uuid, identityKey: try json["identity_public_key"].hex,
                    keyEpoch: try json["key_epoch"].int64, counter: try json["counter"].int64,
                    manifestHash: try json["manifest_hash"].hex)
    }

    private func pin(_ json: JSON) throws -> PhoneManifestPin {
        PhoneManifestPin(userId: try json["user_id"].uuid, identityKey: try json["identity_public_key"].hex,
                         keyEpoch: try json["key_epoch"].int64, counter: try json["counter"].int64,
                         signedAtMs: try json["signed_at_ms"].int64, manifestHash: try json["manifest_hash"].hex,
                         phone: try phone(json["phone"]),
                         groups: try json["groups"].array.map { mark in
                             GroupKeyMark(group: try mark["group"].string, groupEpoch: try mark["group_epoch"].int64,
                                          publicKey: try mark["public_key"].hex, keyEpoch: try mark["key_epoch"].int64)
                         },
                         usedKeys: Set(try json["used_keys"].array.map { try $0.hex }))
    }

    private func phone(_ json: JSON) throws -> ManifestPhone {
        ManifestPhone(phoneId: try json["phone_id"].uuid, sealingKey: try json["sealing_key"].hex,
                      uploadKey: try json["upload_key"].hex)
    }

    private func manifest(_ item: JSON, previousHash: Data? = nil) throws -> PhoneManifest {
        let identity = try Curve25519.Signing.PrivateKey(rawRepresentation: try item["identity_seed"].hex)
        return PhoneManifest(
            userId: try item["user_id"].uuid, keyEpoch: try item["key_epoch"].int64, counter: try item["counter"].int64,
            signedAtMs: try item["signed_at_ms"].int64, previousHash: try previousHash ?? item["previous_hash"].hex,
            change: try #require(KeyChangeKind(rawValue: try item["change"].int64)),
            identityKey: identity.publicKey.rawRepresentation, signingPhoneId: try item["signing_phone_id"].uuid,
            phones: try item["phones"].array.map(phone),
            groups: try groups(item),
            grants: try item["grants"].array.map { ManifestGrant(grantId: try $0["grant_id"].uuid, hash: try $0["hash"].hex) }
        )
    }

    private func groups(_ json: JSON) throws -> [ManifestGroupKey] {
        try json["groups"].array.map { group in
            ManifestGroupKey(group: try group["group"].string, groupEpoch: try group["group_epoch"].int64,
                             publicKey: try group["public_key"].hex)
        }
    }
}
