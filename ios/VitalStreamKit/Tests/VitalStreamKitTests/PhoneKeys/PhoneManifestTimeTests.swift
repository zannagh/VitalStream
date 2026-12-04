import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The signing time and the repair of a wrong one, through the signer and as another device sees it.
struct PhoneManifestTimeTests {
    private static let year: TimeInterval = 365 * 86_400
    private let today = Date(timeIntervalSince1970: 1_767_225_600)
    private let identity = Curve25519.Signing.PrivateKey()
    private let user = UUID()
    private let phone = ManifestPhone(
        phoneId: UUID(), sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
        uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
    private let slots: FakeManifestSlots

    init() {
        slots = FakeManifestSlots([user: PhoneManifestSlot(base: .newAccount)])
    }

    private var future: Date {
        today.addingTimeInterval(10 * Self.year)
    }

    @Test func theOwnerIsAskedWithTheDateAndNothingIsStoredBefore() throws {
        let question = try #require(TimeAnswering.question { try sign(genesis(), SigningClock(now: today, server: nil)) })
        #expect(question.manifestDigest.count == 32)
        #expect(question == TimeQuestion(purpose: .signing, shownAtMs: ms(today), reasons: [.noLast, .serverMissing], counter: 1,
                                         askedAtMs: ms(today), manifestDigest: question.manifestDigest))
        #expect(slots.slot(user)?.unconfirmed == [])
        let signed = try TimeAnswering.answering(today, server: nil) { try sign(genesis(), $0) }
        #expect(try SignedPhoneManifest(parsing: signed).manifest.signedAtMs == ms(today) + 30_000)
    }

    @Test func aWrongServerTimeCausesAQuestionAndNeverSetsTheDate() throws {
        let first = try confirmed(genesis(), today)
        let question = TimeAnswering.question { try sign(next(first, 2), SigningClock(now: today, server: future)) }
        #expect(question?.reasons == [.serverDiffers])
        let signed = try TimeAnswering.answering(today, server: future) { try sign(next(first, 2), $0) }
        #expect(try SignedPhoneManifest(parsing: signed).manifest.signedAtMs == ms(today) + 30_000)
    }

    @Test func aPhoneWithNoUsableClockSignsNothing() throws {
        for date in [Date(timeIntervalSince1970: 0), Date(timeIntervalSince1970: -5), Date(timeIntervalSince1970: .infinity)] {
            #expect(throws: PhoneManifestSigningError.clockUnusable) { try sign(genesis(), SigningClock(now: date, server: today)) }
        }
    }

    @Test func afterAFutureManifestOnlyACorrectionIsSigned() throws {
        let first = try confirmed(genesis(), today)
        let second = try confirmed(next(first, 2), future)
        #expect(throws: PhoneManifestSigningError.needsCorrection) { try sign(next(second, 3), SigningClock(now: today, server: today)) }
        let run = try correct(today)
        #expect(run.count == 1)
        try PhoneManifestSigner.confirm(run[0], userId: user, slots: slots, now: today)
        _ = try sign(next(run[0], 4), SigningClock(now: today.addingTimeInterval(60), server: today.addingTimeInterval(60)))
    }

    @Test func aCorrectionAlwaysAsksTheOwner() throws {
        let first = try confirmed(genesis(), today)
        _ = try confirmed(next(first, 2), future)
        let question = TimeAnswering.question { try correct(SigningClock(now: today, server: today)) }
        let lastGood = try SignedPhoneManifest(parsing: first).manifest.signedAtMs
        #expect(question == TimeQuestion(purpose: .correction, shownAtMs: ms(today), reasons: [], counter: 3, askedAtMs: ms(today),
                                         manifestDigest: question?.manifestDigest ?? Data(), datedAtMs: lastGood))
        #expect(question?.manifestDigest.count == 32)
        #expect(TimeAnswering.question { try correct(SigningClock(now: today, server: nil)) }?.reasons == [.serverMissing])
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    /// An honest server refuses a future manifest, so it is never confirmed. The correction goes out together with it.
    @Test func aFutureManifestThatStillWaitsIsCorrectedToo() throws {
        let first = try confirmed(genesis(), today)
        let waiting = try TimeAnswering.answering(future, server: future) { try sign(next(first, 2), $0) }
        let other = try otherDevicePin(first)
        let run = try correct(today)
        #expect(run.first == waiting)
        #expect(run.count == 2)
        #expect(try correct(today) == run)
        let seen = try PhoneManifestCorrections.verify(run, against: other, now: today.addingTimeInterval(60))
        #expect(seen.lastGoodAtMs == ms(today) + 30_000)
        try PhoneManifestSigner.confirm(run[1], userId: user, slots: slots, now: today.addingTimeInterval(60))
        #expect(slots.slot(user)?.base == .confirmed(seen.pendingPin.confirmedByOwner()))
    }

    @Test func aFutureFirstManifestIsCorrectedBeforeTheServerTakesIt() throws {
        _ = try TimeAnswering.answering(future, server: future) { try sign(genesis(), $0) }
        let run = try correct(today)
        #expect(run.count == 2)
        try PhoneManifestSigner.confirm(run[1], userId: user, slots: slots, now: today.addingTimeInterval(60))
        _ = try sign(next(run[1], 3), SigningClock(now: today.addingTimeInterval(90), server: today.addingTimeInterval(90)))
    }

    @Test func nothingIsCorrectedWithoutAFutureManifest() throws {
        #expect(throws: PhoneManifestSigningError.nothingToCorrect) { try correct(today) }
        _ = try confirmed(genesis(), today)
        #expect(throws: PhoneManifestSigningError.nothingToCorrect) { try correct(today) }
    }

    @Test func severalFutureManifestsAreCorrectedAtOnce() throws {
        var last = try confirmed(genesis(), today)
        let other = try otherDevicePin(last)
        var run: [Data] = []
        for counter in 2...4 {
            last = try confirmed(next(last, Int64(counter)), future.addingTimeInterval(TimeInterval(counter * 60)))
            run.append(last)
        }
        run += try correct(today)
        let later = today.addingTimeInterval(60)
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: later).steps.count == 4)
        #expect(throws: PhoneManifestRefusal.clockAhead) { try PhoneManifestVerifier.verify(run[0], against: other, now: later) }
    }

    private func otherDevicePin(_ first: Data) throws -> PhoneManifestPin {
        let fingerprint = try Fingerprint.of(identity.publicKey.rawRepresentation, role: .phoneIdentity)
        let firstUse = PhoneManifestFirstUse(userId: user, identityFingerprint: fingerprint, minKeyEpoch: 1, minCounter: 1)
        return try #require(try PhoneManifestVerifier.verifyFirstUse(first, firstUse, now: today.addingTimeInterval(60)).pin)
    }

    private func correct(_ date: Date) throws -> [Data] {
        try TimeAnswering.answering(date, server: date) { try correct($0) }
    }

    private func correct(_ clock: SigningClock) throws -> [Data] {
        try PhoneManifestSigner.correctTime(userId: user, identityKey: identity, slots: slots, clock: clock)
    }

    private func sign(_ manifest: PhoneManifest, _ clock: SigningClock) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: identity, slots: slots, clock: clock)
    }

    private func confirmed(_ manifest: PhoneManifest, _ date: Date) throws -> Data {
        let signed = try TimeAnswering.answering(date, server: date) { try sign(manifest, $0) }
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: date.addingTimeInterval(30))
        return signed
    }

    private func ms(_ date: Date) -> Int64 {
        TimeAnswering.ms(date)
    }

    private func genesis() -> PhoneManifest {
        manifest(1, Data(), .genesis)
    }

    private func next(_ signed: Data, _ counter: Int64) -> PhoneManifest {
        manifest(counter, Data(SHA256.hash(data: signed)), .none)
    }

    private func manifest(_ counter: Int64, _ previous: Data, _ change: KeyChangeKind) -> PhoneManifest {
        PhoneManifest(
            userId: user, keyEpoch: 1, counter: counter, signedAtMs: 1, previousHash: previous, change: change,
            identityKey: identity.publicKey.rawRepresentation, signingPhoneId: phone.phoneId, phones: [phone], groups: [], grants: [])
    }
}
