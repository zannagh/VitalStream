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

    @Test func theOwnerTypesBackTwoRandomGroupsOfTheRecoveryCode() throws {
        let plan = try PhoneMovePlan.make(userId: userId, phoneId: UUID(), oldSigned: oldSigned, handoff: handoff)
        let groups = plan.keys.recoveryCode.formatted().split(separator: "-").map(String.init)
        let (first, second) = (plan.recoveryChallenge[0], plan.recoveryChallenge[1])
        #expect(plan.recoveryChallenge.count == 2 && first < second && second < 8)

        #expect(plan.confirmsRecovery([first: groups[first], second: " \(groups[second].lowercased()) "]))
        #expect(!plan.confirmsRecovery([first: groups[first]]))
        #expect(!plan.confirmsRecovery([first: groups[first], second: groups[first] == groups[second] ? "!!!!" : groups[first]]))
        let other = (0..<8).first { !plan.recoveryChallenge.contains($0) }!
        #expect(!plan.confirmsRecovery([first: groups[first], other: groups[other]]))
        #expect(plan.recovery.verifier.count == 32)
    }

    @Test func aHandoffOfAnotherIdentityKeyMakesNoPlan() throws {
        let other = KeyHandoffKeys(identity: Curve25519.Signing.PrivateKey(), groups: handoff.groups)
        #expect(throws: VS1Error.unacceptableKey) {
            try PhoneMovePlan.make(userId: userId, phoneId: UUID(), oldSigned: oldSigned, handoff: other)
        }
    }

    @Test func theTestReadNeedsARecordThatOpensForEveryListedEpoch() throws {
        let group = try #require(handoff.groups.first { $0.group == "activity" })
        let epoch = PhoneMoveTestEpoch(group: "activity", groupEpoch: 1)
        let good = try record(group, payload: Data("{\"v\":1}".utf8))
        try PhoneMoveTestRead.check(PhoneMoveTestAnswer(epochs: [epoch], records: [good]), keys: handoff, userId: userId)
        try PhoneMoveTestRead.check(PhoneMoveTestAnswer(epochs: [], records: []), keys: handoff, userId: userId)

        let refusal = PhoneMoveRefusal.testReadFailed(group: "activity", groupEpoch: 1)
        let damaged = try record(group, payload: Data("{}".utf8), damaged: true)
        let refused: [(String, PhoneMoveTestAnswer)] = [
            ("a listed epoch without a record", PhoneMoveTestAnswer(epochs: [epoch], records: [])),
            ("a listed epoch whose record does not open", PhoneMoveTestAnswer(epochs: [epoch], records: [damaged])),
            ("a record of an epoch not listed", PhoneMoveTestAnswer(epochs: [], records: [good])),
            ("an epoch listed twice", PhoneMoveTestAnswer(epochs: [epoch, epoch], records: [good])),
        ]
        for (name, answer) in refused {
            #expect(throws: refusal, "\(name)") { try PhoneMoveTestRead.check(answer, keys: handoff, userId: userId) }
        }
        let elsewhere = HandoffGroupKey(group: "activity", groupEpoch: 7, privateKey: .init())
        let unknown = PhoneMoveTestAnswer(
            epochs: [PhoneMoveTestEpoch(group: "activity", groupEpoch: 7)],
            records: [try record(elsewhere, payload: Data("{}".utf8))])
        #expect(throws: PhoneMoveRefusal.testReadFailed(group: "activity", groupEpoch: 7)) {
            try PhoneMoveTestRead.check(unknown, keys: handoff, userId: userId)
        }
    }

    /// `vs1/move-samples.json`: the server's answer decodes, and its record opens with the vector's group key.
    @Test func theServersAnswerOpens() throws {
        let vector = try VectorFile.load("vs1/move-samples.json")
        let raw = try JSONSerialization.data(withJSONObject: try #require(vector["answer"].value))
        let answer = try JSONDecoder().decode(PhoneMoveTestAnswer.self, from: raw)
        let keys = KeyHandoffKeys(
            identity: Curve25519.Signing.PrivateKey(),
            groups: [HandoffGroupKey(
                group: "vitals", groupEpoch: 1,
                privateKey: try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["group_private_key"].hex))])
        try PhoneMoveTestRead.check(answer, keys: keys, userId: try vector["user_id"].uuid)
        #expect(answer.epochs == [PhoneMoveTestEpoch(group: "vitals", groupEpoch: 1)])
    }

    private func record(_ group: HandoffGroupKey, payload: Data, damaged: Bool = false) throws -> PhoneMoveTestRecord {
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
            ciphertext: damaged ? Data(sealed.dropFirst(SamplePayloadCipher.nonceSize).reversed())
                : sealed.dropFirst(SamplePayloadCipher.nonceSize),
            enc: sealedKey.encapsulatedKey,
            wrapped: sealedKey.wrappedKey, commitTag: sealedKey.commitTag)
    }
}
