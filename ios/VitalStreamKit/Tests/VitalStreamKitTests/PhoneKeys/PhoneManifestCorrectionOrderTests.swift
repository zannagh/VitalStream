import Foundation

import Testing
@testable import VitalStreamKit

/// What a correction may cover when manifests wait: good ones go to the server alone first, so the correction run is
/// one every verifier accepts as a whole.
struct PhoneManifestCorrectionOrderTests {
    private static let hour: TimeInterval = 3600
    private let account = SignerHarness()
    private let today = SignerHarness.today

    @Test func aGoodWaitingManifestIsConfirmedBeforeTheCorrection() throws {
        let first = try account.confirmed(account.genesis())
        var other = try account.otherDevicePin(first)
        let good = try account.sign(account.next(first))
        let ahead = try account.sign(account.next(good), today.addingTimeInterval(30 * SignerHarness.day))
        let fixed = today.addingTimeInterval(600)
        #expect(throws: PhoneManifestSigningError.confirmGoodFirst([good])) { try account.correct(fixed) }
        other = try PhoneManifestSteps.next(good, after: other, now: fixed).pin
        try account.confirm(good, fixed)
        let run = try account.correct(fixed)
        #expect(run.first == ahead)
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: fixed).steps.map(\.counter) == [3, 4])
        try account.confirm(run[1], fixed)
        #expect(account.slot?.unconfirmed == [])
    }

    /// On first use the genesis counts as part of a run, so a good genesis must be confirmed first too.
    @Test func aGoodWaitingGenesisIsConfirmedBeforeTheCorrection() throws {
        let first = try account.sign(account.genesis())
        let ahead = try account.sign(account.next(first), today.addingTimeInterval(30 * SignerHarness.day))
        let fixed = today.addingTimeInterval(600)
        #expect(throws: PhoneManifestSigningError.confirmGoodFirst([first])) { try account.correct(fixed) }
        try account.confirm(first, fixed)
        let run = try account.correct(fixed)
        #expect(run.first == ahead)
        let other = try account.otherDevicePin(first)
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: fixed).steps.map(\.counter) == [2, 3])
    }

    /// 16 future manifests wait: the next one is answered with needsCorrection, so the app starts the correction.
    @Test func sixteenWaitingFutureManifestsNeedACorrection() throws {
        let fast = today.addingTimeInterval(365 * SignerHarness.day)
        let first = try account.confirmed(account.genesis())
        var last = first
        for _ in 1...16 {
            last = try account.sign(account.next(last), fast)
        }
        #expect(throws: PhoneManifestSigningError.needsCorrection) { try account.sign(account.next(last)) }
        let run = try account.correct(today)
        #expect(run.count == 17)
        #expect(try PhoneManifestCorrections.verify(run, against: account.otherDevicePin(first), now: today).steps.count == 17)
    }

    /// A slot without the confirmed bytes, from an older store: confirming the pinned manifest again does nothing.
    @Test func confirmingThePinnedManifestAgainDoesNothing() throws {
        let first = try account.confirmed(account.genesis())
        try account.slots.update(account.user) { $0.sent = [] }
        try account.confirm(first)
        #expect(account.slot?.unconfirmed == [])
    }

    @Test func signingAConfirmedManifestAgainGivesItsBytes() throws {
        let first = try account.confirmed(account.genesis())
        let second = try account.confirmed(account.next(first))
        #expect(try account.sign(account.next(first)) == second)
    }

    /// A good manifest 12 hours ahead of the clock: the correction takes its time, not the clock's.
    @Test func aCorrectionIsDatedAtTheLastGoodManifestIfLater() throws {
        let first = try account.confirmed(account.genesis())
        let later = today.addingTimeInterval(12 * Self.hour)
        let good = try account.confirmed(account.next(first), later, server: later)
        _ = try account.sign(account.next(good), today.addingTimeInterval(30 * SignerHarness.day))
        let goodMs = try SignedPhoneManifest(parsing: good).manifest.signedAtMs
        let asked = try #require(TimeAnswering.question { try PhoneManifestSigner.correctTime(
            userId: account.user, identityKey: account.identity, slots: account.slots, clock: SigningClock(now: today, server: today)) })
        #expect(asked.shownAtMs == TimeAnswering.ms(today))
        #expect(asked.datedAtMs == goodMs)
        let run = try account.correct(today)
        #expect(try SignedPhoneManifest(parsing: run[1]).manifest.signedAtMs == goodMs)
        let other = try PhoneManifestSteps.next(good, after: account.otherDevicePin(first), now: later).pin
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: today).steps.count == 2)
    }

    /// The last good manifest is less than a day before the future one: no time fits, and the phone says so.
    @Test func noCorrectionTimeFitsBetweenGoodAndFuture() throws {
        let first = try account.confirmed(account.genesis())
        let later = today.addingTimeInterval(23 * Self.hour)
        let good = try account.confirmed(account.next(first), later, server: later)
        let ahead = today.addingTimeInterval(30 * Self.hour)
        _ = try account.sign(account.next(good), ahead, server: ahead)
        #expect(throws: PhoneManifestSigningError.correctionTooEarly) { try account.correct(today) }
    }

    /// [f0, c0, f1, c1, f2]: the next correction respects c1, not f0, which c0 already repaired. f0 is less than a day after
    /// c1's time, so counting it would refuse a correction every device accepts.
    @Test func aWaitingCorrectionEndsWhatTheNextOneMustRespect() throws {
        let first = try account.confirmed(account.genesis())
        let f0 = try account.sign(account.next(first), today.addingTimeInterval(30 * Self.hour))
        let c0 = try account.correct(today.addingTimeInterval(2 * Self.hour))[1]
        let f1 = try account.sign(account.next(c0), today.addingTimeInterval(60 * SignerHarness.day))
        let c1 = try account.correct(today.addingTimeInterval(10 * Self.hour))[3]
        _ = try account.sign(account.next(c1), today.addingTimeInterval(90 * SignerHarness.day))
        let run = try account.correct(today.addingTimeInterval(5 * Self.hour))
        #expect(Array(run.prefix(4)) == [f0, c0, f1, c1])
        let c1Ms = try SignedPhoneManifest(parsing: c1).manifest.signedAtMs
        #expect(try SignedPhoneManifest(parsing: run[5]).manifest.signedAtMs == c1Ms)
        let now = today.addingTimeInterval(6 * Self.hour)
        var other = try account.otherDevicePin(first)
        for part in [run[0...1], run[2...3], run[4...5]] {
            other = try PhoneManifestCorrections.verify(Array(part), against: other, now: now).pendingPin.confirmedByOwner()
        }
        #expect(other.counter == 7)
    }

    /// The clock fell back more than a day below a confirmed correction: no new correction may be dated before it, and the
    /// phone says so before it asks the owner.
    @Test func aCorrectionAfterTheClockFellBelowAnEarlierOneIsRefusedFirst() throws {
        let first = try account.confirmed(account.genesis())
        let ahead = try account.sign(account.next(first), today.addingTimeInterval(30 * SignerHarness.day))
        let run = try account.correct(today.addingTimeInterval(10 * SignerHarness.day))
        #expect(run.first == ahead)
        try account.confirm(run[1], today.addingTimeInterval(10 * SignerHarness.day))
        #expect(throws: PhoneManifestSigningError.correctionTooEarly) {
            try PhoneManifestSigner.correctTime(
                userId: account.user, identityKey: account.identity, slots: account.slots, clock: SigningClock(now: today, server: today))
        }
    }
}
