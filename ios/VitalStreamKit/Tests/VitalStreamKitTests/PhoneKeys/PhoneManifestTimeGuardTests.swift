import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The owner's "yes" in the real flow, and the signer stopping before a run grows past repair.
struct PhoneManifestTimeGuardTests {
    private static let day: TimeInterval = 86_400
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
        today.addingTimeInterval(3650 * Self.day)
    }

    /// Asked at T1, answered at T2, signed at T2: for signing and for a correction, also when the date shown is the last
    /// manifest's and does not move.
    @Test func aYesGivenAfterTheQuestionCountsWhenSigningAgain() throws {
        let first = try confirmed(genesis(), today)
        let slow = today.addingTimeInterval(-3600)
        let asked = try #require(TimeAnswering.question { try sign(next(first, 2), SigningClock(now: slow, server: today)) })
        #expect(asked.shownAtMs == ms(today) + 30_000)
        let later = slow.addingTimeInterval(300)
        let signed = try sign(next(first, 2), SigningClock(now: later, server: today, confirmation: asked.answered(atMs: ms(later))))
        try PhoneManifestSigner.confirm(signed, userId: user, slots: slots, now: later)
        let ahead = try confirmed(next(signed, 3), future)
        let correctionAsked = try #require(TimeAnswering.question { try correct(SigningClock(now: today, server: today)) })
        let answer = today.addingTimeInterval(120)
        _ = try correct(SigningClock(now: answer, server: answer, confirmation: correctionAsked.answered(atMs: ms(answer))))
        _ = ahead
    }

    @Test func aLateYesIsAskedAgain() throws {
        let asked = try #require(TimeAnswering.question { try sign(genesis(), SigningClock(now: today, server: today)) })
        let late = today.addingTimeInterval(601)
        let again = TimeAnswering.question {
            try sign(genesis(), SigningClock(now: late, server: late, confirmation: asked.answered(atMs: ms(late))))
        }
        #expect(again?.shownAtMs == ms(late))
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    @Test func aReusedYesIsAskedAgain() throws {
        let asked = try #require(TimeAnswering.question { try sign(genesis(), SigningClock(now: today, server: today)) })
        let yes = asked.answered(atMs: ms(today) + 10_000)
        let tooLong = today.addingTimeInterval(10 + 601)
        #expect(TimeAnswering.question { try sign(genesis(), SigningClock(now: tooLong, server: tooLong, confirmation: yes)) } != nil)
        let before = TimeQuestion(purpose: .signing, shownAtMs: ms(today), reasons: [.noLast], counter: 1, askedAtMs: ms(today) + 20_000)
        #expect(!before.answered(atMs: ms(today) + 10_000).covers(before, nowMs: ms(today) + 30_000))
        let first = try sign(genesis(), SigningClock(now: today.addingTimeInterval(20), server: today, confirmation: yes))
        try PhoneManifestSigner.confirm(first, userId: user, slots: slots, now: today.addingTimeInterval(20))
        let skew = today.addingTimeInterval(25)
        #expect(TimeAnswering.question { try sign(next(first, 2), SigningClock(now: skew, server: future, confirmation: yes)) } != nil)
        let forSigning = TimeQuestion(purpose: .signing, shownAtMs: ms(today), reasons: [], counter: 3, askedAtMs: ms(today))
        let forCorrection = TimeQuestion(purpose: .correction, shownAtMs: ms(today), reasons: [], counter: 3, askedAtMs: ms(today))
        #expect(!forSigning.answered(atMs: ms(today)).covers(forCorrection, nowMs: ms(today)))
        #expect(!forSigning.answered(atMs: ms(today)).covers(
            TimeQuestion(purpose: .signing, shownAtMs: ms(today) + 600_001, reasons: [], counter: 3, askedAtMs: ms(today)),
            nowMs: ms(today)))
    }

    /// Each rule of the answer on its own: same manifest, still within 10 minutes of the answer.
    @Test func aYesCoversOneManifestForTenMinutes() {
        let asked = TimeQuestion(purpose: .signing, shownAtMs: 9_000_000, reasons: [.longAgo], counter: 4, askedAtMs: 1_000_000)
        let yes = asked.answered(atMs: 1_100_000)
        #expect(yes.covers(asked, nowMs: 1_700_000))
        #expect(!yes.covers(asked, nowMs: 1_700_001))
        let other = TimeQuestion(purpose: .signing, shownAtMs: 9_000_000, reasons: [.longAgo], counter: 5, askedAtMs: 1_000_000)
        #expect(!yes.covers(other, nowMs: 1_100_000))
        let laterDate = TimeQuestion(purpose: .signing, shownAtMs: 9_000_000, reasons: [.longAgo], counter: 4, askedAtMs: 1_000_000,
                                     datedAtMs: 9_600_001)
        #expect(!yes.covers(laterDate, nowMs: 1_100_000))
    }

    @Test func aSeventeenthFutureManifestIsNotSigned() throws {
        var last = try confirmed(genesis(), today)
        for counter in 2...17 {
            last = try confirmed(next(last, Int64(counter)), future, server: today)
        }
        #expect(throws: PhoneManifestSigningError.tooManyFuture) {
            try TimeAnswering.answering(future, server: today) { try sign(next(last, 18), $0) }
        }
        #expect(slots.slot(user)?.unconfirmed == [])
        _ = try TimeAnswering.answering(today, server: today) { try correct($0) }
    }

    /// Another manifest at the same counter needs its own yes, even within the 10 minutes.
    @Test func aYesCoversOneManifestContentOnly() throws {
        let first = try confirmed(genesis(), today)
        let asked = try #require(TimeAnswering.question { try sign(next(first, 2), SigningClock(now: today, server: future)) })
        let yes = asked.answered(atMs: ms(today) + 1000)
        let other = manifest(2, Data(SHA256.hash(data: first)), .none, grants: 1)
        let clock = SigningClock(now: today.addingTimeInterval(2), server: future, confirmation: yes)
        #expect(TimeAnswering.question { try sign(other, clock) } != nil)
        _ = try sign(next(first, 2), clock)
    }

    /// The yes is bound to the bytes that are signed: the previous key comes from the signer's argument, never from the
    /// manifest given, also for a change that keeps the identity key.
    @Test func theDigestTakesThePreviousKeyThatIsSigned() throws {
        let first = try confirmed(genesis(), today)
        let clock = SigningClock(now: today, server: nil)
        var stray = next(first, 2)
        stray.previousIdentityKey = Data(repeating: 7, count: 32)
        let plain = try #require(TimeAnswering.question { try sign(next(first, 2), clock) })
        #expect(TimeAnswering.question { try sign(stray, clock) }?.manifestDigest == plain.manifestDigest)
        let withPrevious = TimeAnswering.question {
            try PhoneManifestSigner.sign(
                next(first, 2), identityKey: identity, previousIdentityKey: Curve25519.Signing.PrivateKey(), slots: slots, clock: clock)
        }
        #expect(withPrevious?.manifestDigest != plain.manifestDigest)
    }

    /// Case (a) of the review: 16 signed without a server time, then one with it. The times show 17 future: refused.
    @Test func sixteenWithoutAServerTimeThenOneWithItIsRefused() throws {
        var last = try confirmed(genesis(), future, server: nil)
        for counter in 2...16 {
            last = try confirmed(next(last, Int64(counter)), future, server: nil)
        }
        #expect(throws: PhoneManifestSigningError.tooManyFuture) {
            try TimeAnswering.answering(future, server: today) { try sign(next(last, 17), $0) }
        }
    }

    /// Case (b): 15 measured with a server time, then the 16th and 17th without one. The 17th is refused.
    @Test func fifteenMeasuredThenTwoWithoutAServerTimeIsRefused() throws {
        var last = try confirmed(genesis(), future, server: today)
        for counter in 2...15 {
            last = try confirmed(next(last, Int64(counter)), future, server: today)
        }
        last = try confirmed(next(last, 16), future, server: nil)
        #expect(throws: PhoneManifestSigningError.tooManyFuture) {
            try TimeAnswering.answering(future, server: nil) { try sign(next(last, 17), $0) }
        }
    }

    /// No server time, so no second clock: a fast phone signs at most 16 in a row, then must be repaired.
    @Test func withoutAServerTimeAFastPhoneStopsAtSixteen() throws {
        var last = try confirmed(genesis(), future, server: nil)
        for counter in 2...16 {
            last = try confirmed(next(last, Int64(counter)), future, server: nil)
        }
        #expect(throws: PhoneManifestSigningError.tooManyFuture) {
            try TimeAnswering.answering(future, server: nil) { try sign(next(last, 17), $0) }
        }
        #expect(slots.slot(user)?.unconfirmed == [])
    }

    @Test func aServerTimeEndsTheCountWhenItShowsNothingFuture() throws {
        var last = try confirmed(genesis(), today, server: nil)
        for counter in 2...16 {
            last = try confirmed(next(last, Int64(counter)), today.addingTimeInterval(TimeInterval(counter)), server: nil)
        }
        last = try confirmed(next(last, 17), today.addingTimeInterval(60), server: today.addingTimeInterval(60))
        _ = try confirmed(next(last, 18), today.addingTimeInterval(90), server: nil)
    }

    private func sign(_ manifest: PhoneManifest, _ clock: SigningClock) throws -> Data {
        try PhoneManifestSigner.sign(manifest, identityKey: identity, slots: slots, clock: clock)
    }

    private func correct(_ clock: SigningClock) throws -> [Data] {
        try PhoneManifestSigner.correctTime(userId: user, identityKey: identity, slots: slots, clock: clock)
    }

    private func confirmed(_ manifest: PhoneManifest, _ date: Date, server: Date? = nil) throws -> Data {
        let signed = try TimeAnswering.answering(date, server: server == nil ? nil : server) { try sign(manifest, $0) }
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

    private func manifest(_ counter: Int64, _ previous: Data, _ change: KeyChangeKind, grants: Int = 0) -> PhoneManifest {
        PhoneManifest(
            userId: user, keyEpoch: 1, counter: counter, signedAtMs: 1, previousHash: previous, change: change,
            identityKey: identity.publicKey.rawRepresentation, signingPhoneId: phone.phoneId, phones: [phone], groups: [],
            grants: (0..<grants).map { _ in ManifestGrant(grantId: UUID(), hash: Data(count: 32)) })
    }
}
