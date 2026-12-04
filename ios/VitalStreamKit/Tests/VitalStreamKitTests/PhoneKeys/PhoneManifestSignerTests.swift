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
    private let now = Date(timeIntervalSince1970: 1000)
    private let slots: FakeManifestSlots

    init() {
        let empty = PhoneManifestSlot(base: .newAccount)
        slots = FakeManifestSlots([user: empty, other: empty])
    }

    @Test func signingAgainReturnsTheStoredBytes() throws {
        let first = try sign(genesis())
        #expect(slots.slot(user)?.unconfirmed == [first])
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

    /// A clock that ran an hour fast and was corrected: the next manifest keeps the last time instead of going back.
    @Test func timeNeverGoesBack() throws {
        let first = try confirmed(genesis(), at: 5000)
        let second = try sign(next(after: first), at: 1400)
        #expect(try SignedPhoneManifest(parsing: second).manifest.signedAtMs == 5_000_000)
    }

    @Test func everyRuleOfTheVerifierHoldsBeforeStoring() throws {
        let first = try confirmed(genesis())
        #expect(throws: PhoneManifestRefusal.gap) { try sign(manifest(counter: 3, previous: hash(first), change: .none)) }
        #expect(throws: PhoneManifestRefusal.rollback) { try sign(genesis(), at: 2000) }
        #expect(throws: PhoneManifestRefusal.brokenChain) { try sign(manifest(counter: 2, previous: Data(count: 32), change: .none)) }
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    @Test func aNewAccountStartsWithTheGenesisOnly() throws {
        #expect(throws: PhoneManifestRefusal.brokenChain) { try sign(manifest(counter: 2, previous: Data(count: 32), change: .none)) }
    }

    @Test func nothingElseIsSignedUntilTheServerConfirms() throws {
        let first = try sign(genesis())
        #expect(throws: PhoneManifestSigningError.awaitingConfirmation) { try sign(manifest(counter: 1, previous: Data(), change: .genesis, grants: 1)) }
        #expect(throws: PhoneManifestSigningError.awaitingConfirmation) { try sign(next(after: first), at: 2000) }
        #expect(slots.slot(user)?.unconfirmed == [first])
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        let second = try sign(next(after: first), at: 2000)
        #expect(slots.slot(user)?.unconfirmed == [second])
    }

    @Test func onlyTheWaitingManifestCanBeConfirmed() throws {
        let first = try sign(genesis())
        #expect(throws: PhoneManifestSigningError.notWaiting) {
            try PhoneManifestSigner.confirm(first + Data([0]), userId: user, slots: slots, now: now)
        }
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now)
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    @Test func accountsDoNotShareASlot() throws {
        let first = try sign(genesis())
        let second = try sign(manifest(counter: 1, previous: Data(), change: .genesis, account: other))
        #expect(slots.slot(user)?.unconfirmed == [first])
        #expect(slots.slot(other)?.unconfirmed == [second])
        #expect(throws: PhoneManifestSigningError.noSlot) {
            try sign(manifest(counter: 1, previous: Data(), change: .genesis, account: UUID()))
        }
    }

    @Test func whenStoringFailsNothingIsReturnedOrConfirmed() throws {
        slots.failStoring(true)
        #expect(throws: VectorError.missing) { try sign(genesis()) }
        #expect(slots.slot(user)?.unconfirmed == [])
        slots.failStoring(false)
        let first = try sign(genesis())
        slots.failStoring(true)
        #expect(throws: VectorError.missing) { try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: now) }
        #expect(slots.slot(user)?.unconfirmed == [first])
    }

    @Test func callsAtTheSameTimeSignOnce() async throws {
        let wanted = genesis()
        let results = await withTaskGroup(of: Data?.self) { group in
            for _ in 0..<20 {
                group.addTask { try? sign(wanted) }
            }
            return await group.reduce(into: Set<Data?>()) { $0.insert($1) }
        }
        #expect(results == [slots.slot(user)?.unconfirmed.last])
        #expect(slots.slot(user)?.unconfirmed.count == 1)
    }

    private func sign(
        _ manifest: PhoneManifest, key: Curve25519.Signing.PrivateKey? = nil, previous: Curve25519.Signing.PrivateKey? = nil,
        at seconds: TimeInterval = 1000
    ) throws -> Data {
        let time = Date(timeIntervalSince1970: seconds)
        let yes = OwnerTimeConfirmation(purpose: .signing, shownAtMs: Int64(seconds * 1000), reasons: [.noLast],
                                        confirmedAtMs: Int64(seconds * 1000))
        return try PhoneManifestSigner.sign(manifest, identityKey: key ?? identity, previousIdentityKey: previous, slots: slots,
                                            clock: SigningClock(now: time, server: time, confirmation: yes))
    }

    private func confirmed(_ manifest: PhoneManifest, at seconds: TimeInterval = 1000) throws -> Data {
        let signed = try sign(manifest, at: seconds)
        try PhoneManifestSigner.confirm(signed, userId: manifest.userId, slots: slots, now: Date(timeIntervalSince1970: seconds))
        return signed
    }

    private func genesis() -> PhoneManifest {
        manifest(counter: 1, previous: Data(), change: .genesis)
    }

    private func next(after signed: Data) -> PhoneManifest {
        manifest(counter: 2, previous: hash(signed), change: .none)
    }

    private func manifest(
        counter: Int64, previous: Data, change: KeyChangeKind, epoch: Int64 = 1, key: Curve25519.Signing.PrivateKey? = nil,
        phone: ManifestPhone? = nil, account: UUID? = nil, grants: Int = 0
    ) -> PhoneManifest {
        PhoneManifest(
            userId: account ?? user, keyEpoch: epoch, counter: counter, signedAtMs: 1, previousHash: previous, change: change,
            identityKey: (key ?? identity).publicKey.rawRepresentation, signingPhoneId: self.phone.phoneId,
            phones: [phone ?? self.phone], groups: [],
            grants: (0..<grants).map { _ in ManifestGrant(grantId: UUID(), hash: Data(count: 32)) })
    }

    private func hash(_ signed: Data) -> Data {
        Data(SHA256.hash(data: signed))
    }
}
