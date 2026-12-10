import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A new account's first manifest: a change 1 at key epoch 1 and counter 1, a first key for every group but the context
/// ones, keys sealed under the new RK with no history, and the recovery kit the owner confirms.
struct PhoneSetupPlanTests {
    private let userId = UUID()
    private let phoneId = UUID()
    private let now = Date(timeIntervalSince1970: 1_800_000_000)

    @Test func theGenesisListsAFirstKeyForEveryGroupButContext_AndVerifiesAsAFirstUse() throws {
        let plan = try PhoneMovePlan.genesis(userId: userId, phoneId: phoneId)
        let manifest = plan.manifest
        #expect(manifest.change == .genesis)
        #expect(manifest.keyEpoch == 1 && manifest.counter == 1)
        #expect(manifest.previousHash.isEmpty)
        #expect(manifest.phones.map(\.phoneId) == [phoneId])
        #expect(manifest.grants.isEmpty)
        let names = manifest.groups.map(\.group)
        #expect(names == VS1TypeGroups.groups.subtracting(["location", "device"]).sorted())
        #expect(manifest.groups.allSatisfy { $0.groupEpoch == 1 })

        let slots = FakeManifestSlots([userId: PhoneManifestSlot(base: .newAccount)])
        let signed = try TimeAnswering.answering(now, server: now, delay: 0) { clock in
            try PhoneManifestSigner.sign(manifest, identityKey: plan.keys.identity, slots: slots, clock: clock)
        }
        let firstUse = PhoneManifestFirstUse(
            userId: userId, identityFingerprint: try Fingerprint.of(manifest.identityKey, role: .phoneIdentity),
            minKeyEpoch: 1, minCounter: 1)
        let check = try PhoneManifestVerifier.verifyFirstUse(signed, firstUse, now: now)
        #expect(check.manifest.change == .genesis)
        try PhoneManifestSigner.confirm(signed, userId: userId, slots: slots, now: now)
        guard case .confirmed(let pin) = try #require(slots.slot(userId)).base else {
            Issue.record("the genesis was not confirmed")
            return
        }
        #expect(pin.counter == 1)
    }

    @Test func theSealsHoldTheIdentityAndEveryGroupKey_WithoutHistory() throws {
        let plan = try PhoneMovePlan.genesis(userId: userId, phoneId: phoneId)
        #expect(plan.seals.count == 1 + plan.manifest.groups.count)
        #expect(plan.seals.first?.target == "identity")
        for (seal, group) in zip(plan.seals.dropFirst(), plan.keys.groups) {
            let context = try KeySealContext.key(
                userId: userId, keyEpoch: 1, target: group.group, groupEpoch: 1, publicKey: seal.publicKey)
            let opened = try PhoneKeySeal.open(seal.sealed, under: plan.keys.rootKey, context: context)
            #expect(opened == group.privateKey.rawRepresentation)
        }
        let expected = try RecoveryVerifier.derive(
            code: plan.keys.recoveryCode.key.withUnsafeBytes { Data($0) }, userId: userId, recoveryId: plan.recovery.recoveryId)
        #expect(plan.recovery.verifier == expected)
    }

    @Test func theKitIsConfirmedOnlyByTheTwoAskedGroups() throws {
        let plan = try PhoneMovePlan.genesis(userId: userId, phoneId: phoneId)
        let groups = plan.keys.recoveryCode.formatted().split(separator: "-").map(String.init)
        let asked = Dictionary(uniqueKeysWithValues: plan.recoveryChallenge.map { ($0, groups[$0].lowercased()) })
        #expect(plan.recoveryChallenge.count == 2)
        #expect(plan.confirmsRecovery(asked))
        var wrong = asked
        wrong[plan.recoveryChallenge[0]] = "0000"
        #expect(!plan.confirmsRecovery(wrong))
        #expect(!plan.confirmsRecovery([plan.recoveryChallenge[0]: groups[plan.recoveryChallenge[0]]]))
    }
}
