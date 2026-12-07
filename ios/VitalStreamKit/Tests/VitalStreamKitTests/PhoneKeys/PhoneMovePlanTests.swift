import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's side of the move: the test read, the change 2 signed on the server's last manifest, the seals the server
/// keeps, and the recovery kit the owner confirms.
struct PhoneMovePlanTests {
    private let vector: JSON
    private let oldSigned: Data
    private let oldPin: ManifestPin
    private let handoff: KeyHandoffKeys
    private let userId: UUID
    private let now: Date

    init() throws {
        vector = try VectorFile.load("vs1/phone-manifest.json")
        let check = try #require(try vector["checks"].array.first { try $0["name"].string == "handover from server keys" })
        oldSigned = try check["v1_pin"]["signed"].hex
        oldPin = try PhoneManifestReader.oldPin(check["v1_pin"])
        let old = try SignedManifest(parsing: oldSigned).manifest
        userId = old.userId
        now = Date(timeIntervalSince1970: Double(try vector["now_unix"].int64))
        let seed = try VectorFile.load("vs1/manifest.json")["keys"]["ik0"]["seed"].hex
        handoff = KeyHandoffKeys(
            identity: try Curve25519.Signing.PrivateKey(rawRepresentation: seed),
            groups: old.groups.map { HandoffGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, privateKey: .init()) })
    }

    @Test func theChange2IsAHandoverFromTheServersLastManifest_AndItsSealsCoverIt() throws {
        let plan = try PhoneMovePlan.make(userId: userId, phoneId: UUID(), oldSigned: oldSigned, handoff: handoff)
        let slots = FakeManifestSlots([userId: PhoneManifestSlot(base: .serverKeys(signed: oldSigned, pin: oldPin))])
        let signed = try TimeAnswering.answering(now, server: now, delay: 0) { clock in
            try PhoneManifestSigner.sign(
                plan.manifest, identityKey: plan.keys.identity, previousIdentityKey: handoff.identity, slots: slots, clock: clock)
        }

        let check = try PhoneManifestVerifier.verifyHandover(signed, oldSigned: oldSigned, oldPin: oldPin, now: now)
        #expect(check.outcome == .needsConfirmation)
        #expect(plan.seals.count == 1 + plan.manifest.groups.count + handoff.groups.count)
        let identity = try #require(plan.seals.first { $0.target == "identity" })
        #expect(identity.publicKey == plan.manifest.identityKey)
        for group in plan.manifest.groups {
            let found = plan.seals.contains {
                $0.target == group.group && $0.groupEpoch == group.groupEpoch && $0.publicKey == group.publicKey
            }
            #expect(found)
        }
        for seal in plan.seals {
            let context = try KeySealContext.key(
                userId: userId, keyEpoch: plan.manifest.keyEpoch, target: seal.target, groupEpoch: seal.groupEpoch,
                publicKey: seal.publicKey)
            #expect(try PhoneKeySeal.open(seal.sealed, under: plan.keys.rootKey, context: context).count == 32)
        }
        let body = try JSONSerialization.jsonObject(with: JSONEncoder().encode(plan.completion(moveId: UUID(), signed: signed)))
        #expect(Set((body as? [String: Any])?.keys.map { $0 } ?? []) == ["moveId", "manifest", "seals", "recovery"])
    }

    @Test func theOwnerConfirmsTheRecoveryCodesLastGroup() throws {
        let plan = try PhoneMovePlan.make(userId: userId, phoneId: UUID(), oldSigned: oldSigned, handoff: handoff)
        let last = try #require(plan.keys.recoveryCode.formatted().split(separator: "-").last.map(String.init))

        #expect(plan.confirmsRecovery(lastGroup: last))
        #expect(plan.confirmsRecovery(lastGroup: " \(last.lowercased()) "))
        #expect(!plan.confirmsRecovery(lastGroup: last == "0000" ? "1111" : "0000"))
        #expect(plan.recovery.verifier.count == 32)
    }

    @Test func aHandoffOfAnotherIdentityKeyMakesNoPlan() throws {
        let other = KeyHandoffKeys(identity: Curve25519.Signing.PrivateKey(), groups: handoff.groups)
        #expect(throws: VS1Error.unacceptableKey) {
            try PhoneMovePlan.make(userId: userId, phoneId: UUID(), oldSigned: oldSigned, handoff: other)
        }
    }

    @Test func theTestReadOpensEveryRecord_AndStopsAtOneThatDoesNot() throws {
        let group = try #require(handoff.groups.first { $0.group == "activity" })
        let good = try record(group, payload: Data("{\"v\":1}".utf8))
        try PhoneMoveTestRead.check([good], keys: handoff, userId: userId)

        var damaged = try record(group, payload: Data("{\"v\":1}".utf8))
        damaged = PhoneMoveTestRecord(
            uuid: damaged.uuid, type: damaged.type, group: damaged.group, groupEpoch: damaged.groupEpoch,
            startUs: damaged.startUs,
            endUs: damaged.endUs, sourceId: damaged.sourceId, payloadVersion: damaged.payloadVersion, nonce: damaged.nonce,
            ciphertext: Data(damaged.ciphertext.reversed()), enc: damaged.enc, wrapped: damaged.wrapped,
            commitTag: damaged.commitTag)
        #expect(throws: PhoneMoveRefusal.testReadFailed(group: "activity", groupEpoch: 1)) {
            try PhoneMoveTestRead.check([good, damaged], keys: handoff, userId: userId)
        }
        let elsewhere = HandoffGroupKey(group: "activity", groupEpoch: 7, privateKey: .init())
        #expect(throws: PhoneMoveRefusal.testReadFailed(group: "activity", groupEpoch: 7)) {
            try PhoneMoveTestRead.check([try record(elsewhere, payload: Data("{}".utf8))], keys: handoff, userId: userId)
        }
    }

    private func record(_ group: HandoffGroupKey, payload: Data) throws -> PhoneMoveTestRecord {
        let context = DataKeyContext(userId: userId, group: group.group, groupEpoch: group.groupEpoch)
        let (dataKey, sealedKey) = try DataKeySealer.create(groupKey: group.privateKey.publicKey, context: context)
        let (uuid, source) = (UUID(), UUID())
        let type = "HKQuantityTypeIdentifierStepCount"
        let aad = SampleAAD(
            userId: userId, sampleUUID: uuid, type: type, startMicros: 1000, endMicros: 2000, sourceId: source, payloadVersion: 1)
        let sealed = try SamplePayloadCipher.seal(payload, aad: aad, dataKey: dataKey)
        return PhoneMoveTestRecord(
            uuid: uuid, type: type, group: group.group, groupEpoch: group.groupEpoch, startUs: 1000, endUs: 2000,
            sourceId: source,
            payloadVersion: 1, nonce: sealed.prefix(SamplePayloadCipher.nonceSize),
            ciphertext: sealed.dropFirst(SamplePayloadCipher.nonceSize), enc: sealedKey.encapsulatedKey,
            wrapped: sealedKey.wrappedKey, commitTag: sealedKey.commitTag)
    }
}
