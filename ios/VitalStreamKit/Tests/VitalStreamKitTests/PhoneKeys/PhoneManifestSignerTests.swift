import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// One slot per account: checked before it is stored, stored before it is returned, kept until the server confirms.
struct PhoneManifestSignerTests {
    private let identity = Curve25519.Signing.PrivateKey()
    private let phone = ManifestPhone(
        phoneId: UUID(), sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
        uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
    private let user = UUID()
    private let other = UUID()
    private let now = Date(timeIntervalSince1970: 100_000)
    private let slots: FakeManifestSlots

    init() {
        let empty = PhoneManifestSlot(base: .newAccount, unconfirmed: nil)
        slots = FakeManifestSlots([user: empty, other: empty])
    }

    @Test func signingAgainReturnsTheStoredBytes() throws {
        let first = try sign(genesis())
        #expect(slots.slot(user)?.unconfirmed == first)
        #expect(try sign(genesis()) == first)
    }

    @Test func signingAKeyChangeAgainReturnsTheStoredBytes() throws {
        let first = try confirmed(genesis())
        let next = Curve25519.Signing.PrivateKey()
        let newPhone = ManifestPhone(phoneId: phone.phoneId, sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
                                     uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
        let rotation = manifest(counter: 2, previous: hash(first), change: .rotationForCause, epoch: 2, key: next, phone: newPhone)
        let signed = try sign(rotation, key: next, previous: identity)
        #expect(try sign(rotation, key: next, previous: identity) == signed)
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: now)
    }

    /// The reviewer's case: the clock ran an hour fast and was then corrected.
    @Test func aManifestOthersWouldRefuseIsNotStoredAndACorrectedOneCanBeSigned() throws {
        let first = try confirmed(genesis(at: 5000))
        let before = slots.slot(user)
        #expect(throws: PhoneManifestRefusal.rollback) { try sign(next(after: first, at: 4999)) }
        #expect(slots.slot(user) == before)
        _ = try confirmed(next(after: first, at: 5000))
    }

    @Test func everyRuleOfTheVerifierHoldsBeforeStoring() throws {
        let first = try confirmed(genesis())
        let limit = Int64(now.timeIntervalSince1970 * 1000) + 86_400_000
        #expect(throws: PhoneManifestRefusal.clockAhead) { try sign(next(after: first, at: limit + 1)) }
        #expect(throws: PhoneManifestRefusal.gap) { try sign(manifest(counter: 3, previous: hash(first), change: .none)) }
        #expect(throws: PhoneManifestRefusal.rollback) { try sign(genesis(at: 2000)) }
        #expect(throws: PhoneManifestRefusal.brokenChain) { try sign(manifest(counter: 2, previous: Data(count: 32), change: .none)) }
        #expect(slots.slot(user)?.unconfirmed == nil)
    }

    @Test func aNewAccountStartsWithTheGenesisOnly() throws {
        #expect(throws: PhoneManifestRefusal.brokenChain) { try sign(manifest(counter: 2, previous: Data(count: 32), change: .none)) }
    }

    @Test func nothingElseIsSignedUntilTheServerConfirms() throws {
        let first = try sign(genesis())
        #expect(throws: PhoneManifestSigningError.awaitingConfirmation) { try sign(genesis(at: 2000)) }
        #expect(throws: PhoneManifestSigningError.awaitingConfirmation) { try sign(next(after: first, at: 2000)) }
        #expect(slots.slot(user)?.unconfirmed == first)
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        let second = try sign(next(after: first, at: 2000))
        #expect(slots.slot(user)?.unconfirmed == second)
    }

    @Test func onlyTheWaitingManifestCanBeConfirmed() throws {
        let first = try sign(genesis())
        #expect(throws: PhoneManifestSigningError.notWaiting) {
            try PhoneManifestSigner.confirm(first + Data([0]), userId: user, slots: slots, now: now)
        }
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        #expect(slots.slot(user)?.unconfirmed == nil)
    }

    @Test func accountsDoNotShareASlot() throws {
        let first = try sign(genesis())
        let second = try sign(manifest(counter: 1, previous: Data(), change: .genesis, account: other))
        #expect(slots.slot(user)?.unconfirmed == first)
        #expect(slots.slot(other)?.unconfirmed == second)
        #expect(throws: PhoneManifestSigningError.noSlot) {
            try sign(manifest(counter: 1, previous: Data(), change: .genesis, account: UUID()))
        }
    }

    @Test func whenStoringFailsNothingIsReturnedOrConfirmed() throws {
        slots.failStoring(true)
        #expect(throws: VectorError.missing) { try sign(genesis()) }
        #expect(slots.slot(user)?.unconfirmed == nil)
        slots.failStoring(false)
        let first = try sign(genesis())
        slots.failStoring(true)
        #expect(throws: VectorError.missing) { try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now) }
        #expect(slots.slot(user)?.unconfirmed == first)
    }

    @Test func callsAtTheSameTimeSignOnce() async throws {
        let wanted = genesis()
        let results = await withTaskGroup(of: Data?.self) { group in
            for _ in 0..<20 {
                group.addTask { try? sign(wanted) }
            }
            return await group.reduce(into: Set<Data?>()) { $0.insert($1) }
        }
        #expect(results == [slots.slot(user)?.unconfirmed])
        #expect(slots.slot(user)?.unconfirmed != nil)
    }

    private func sign(
        _ manifest: PhoneManifest, key: Curve25519.Signing.PrivateKey? = nil, previous: Curve25519.Signing.PrivateKey? = nil
    ) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: key ?? identity, previousIdentityKey: previous, slots: slots, now: now)
    }

    private func confirmed(_ manifest: PhoneManifest) throws -> Data {
        let signed = try sign(manifest)
        try PhoneManifestSigner.confirm(signed, userId: manifest.userId, slots: slots, now: now)
        return signed
    }

    private func genesis(at time: Int64 = 1000) -> PhoneManifest {
        manifest(counter: 1, previous: Data(), change: .genesis, at: time)
    }

    private func next(after signed: Data, at time: Int64) -> PhoneManifest {
        manifest(counter: 2, previous: hash(signed), change: .none, at: time)
    }

    private func manifest(
        counter: Int64, previous: Data, change: KeyChangeKind, epoch: Int64 = 1, at time: Int64 = 1000,
        key: Curve25519.Signing.PrivateKey? = nil, phone: ManifestPhone? = nil, account: UUID? = nil
    ) -> PhoneManifest {
        PhoneManifest(
            userId: account ?? user, keyEpoch: epoch, counter: counter, signedAtMs: time, previousHash: previous, change: change,
            identityKey: (key ?? identity).publicKey.rawRepresentation, signingPhoneId: self.phone.phoneId,
            phones: [phone ?? self.phone], groups: [], grants: [])
    }

    private func hash(_ signed: Data) -> Data {
        Data(SHA256.hash(data: signed))
    }
}
