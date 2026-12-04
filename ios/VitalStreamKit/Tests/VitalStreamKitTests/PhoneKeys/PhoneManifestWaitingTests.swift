import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// A server that does not confirm: up to 16 manifests wait, each built on the last, and are sent together.
struct PhoneManifestWaitingTests {
    private let account = SignerHarness()

    @Test func upToSixteenManifestsWaitEachBuiltOnTheLast() throws {
        let first = try account.confirmed(account.genesis())
        var last = first
        for _ in 1...16 {
            last = try account.sign(account.next(last))
        }
        #expect(account.slot?.unconfirmed.count == 16)
        #expect(throws: PhoneManifestSigningError.tooManyWaiting) { try account.sign(account.next(last)) }
        let run = try #require(account.slot?.unconfirmed)
        var other = try account.otherDevicePin(first)
        for signed in run {
            other = try PhoneManifestSteps.next(signed, after: other, now: SignerHarness.today).pin
        }
        try account.confirm(last)
        #expect(account.slot?.unconfirmed == [])
        _ = try account.sign(account.next(last))
    }

    @Test func confirmingOneManifestConfirmsTheOnesBefore() throws {
        let first = try account.confirmed(account.genesis())
        let second = try account.sign(account.next(first))
        let third = try account.sign(account.next(second))
        let fourth = try account.sign(account.next(third))
        try account.confirm(third)
        #expect(account.slot?.unconfirmed == [fourth])
        guard case .confirmed(let pin) = account.slot?.base else {
            Issue.record("no pin")
            return
        }
        #expect(pin.counter == 3)
        try account.confirm(third)
        try account.confirm(second)
        #expect(account.slot?.unconfirmed == [fourth])
    }

    @Test func aRotationForCauseBuildsOnTheWaitingManifest() throws {
        let first = try account.confirmed(account.genesis())
        let waiting = try account.sign(account.next(first))
        let newKey = Curve25519.Signing.PrivateKey()
        let newPhone = ManifestPhone(
            phoneId: account.phone.phoneId, sealingKey: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation,
            uploadKey: Curve25519.Signing.PrivateKey().publicKey.rawRepresentation)
        let rotation = account.manifest(
            3, Data(SHA256.hash(data: waiting)), .rotationForCause, key: newKey, epoch: 2, phone: newPhone)
        let signed = try account.sign(rotation, key: newKey, previous: account.identity)
        #expect(account.slot?.unconfirmed == [waiting, signed])
        try account.confirm(signed)
        guard case .confirmed(let pin) = account.slot?.base else {
            Issue.record("no pin")
            return
        }
        #expect(pin.identityKey == newKey.publicKey.rawRepresentation)
    }

    @Test func aWaitingManifestSignedAgainGivesItsBytes() throws {
        let first = try account.confirmed(account.genesis())
        let second = try account.sign(account.next(first))
        let third = try account.sign(account.next(second))
        #expect(try account.sign(account.next(first)) == second)
        #expect(throws: PhoneManifestSigningError.awaitingConfirmation) { try account.sign(account.next(first, grants: 1)) }
        #expect(account.slot?.unconfirmed == [second, third])
    }

    /// Future-dated manifests count toward the 16 whether the server confirmed them or they still wait.
    @Test func waitingFutureManifestsCountTowardTheRun() throws {
        let today = SignerHarness.today
        let fast = today.addingTimeInterval(365 * SignerHarness.day)
        var last = try account.confirmed(account.genesis())
        for _ in 1...10 {
            last = try account.confirmed(account.next(last), fast, server: today)
        }
        for _ in 1...6 {
            last = try account.sign(account.next(last), fast, server: today)
        }
        #expect(throws: PhoneManifestSigningError.tooManyFuture) { try account.sign(account.next(last), fast, server: today) }
    }

    /// The review's case: a clock a year fast. The manifest is stored, the server refuses it, the phone keeps signing on
    /// top of it. While the clock is wrong the question says the server's time differs; once it is right, one correction
    /// repairs the whole run and the server can take it.
    @Test func aClockAYearFastIsRepairedOnceItIsRight() throws {
        let today = SignerHarness.today
        let fast = today.addingTimeInterval(365 * SignerHarness.day)
        let first = try account.confirmed(account.genesis())
        let other = try account.otherDevicePin(first)
        let asked = TimeAnswering.question { try PhoneManifestSigner.sign(
            try account.next(first), identityKey: account.identity, slots: account.slots, clock: SigningClock(now: fast, server: today)) }
        #expect(asked?.reasons.contains(.serverDiffers) == true)
        let second = try account.sign(account.next(first), fast)
        #expect(throws: PhoneManifestRefusal.clockAhead) { try PhoneManifestSteps.next(second, after: other, now: today) }
        #expect(throws: PhoneManifestSigningError.nothingToCorrect) { try account.correct(fast) }
        let third = try account.sign(account.next(second), fast)
        let fixed = today.addingTimeInterval(3600)
        #expect(throws: PhoneManifestSigningError.needsCorrection) { try account.sign(account.next(third), fixed) }
        let run = try account.correct(fixed)
        #expect(run.prefix(2) == [second, third])
        #expect(try PhoneManifestCorrections.verify(run, against: other, now: fixed).steps.map(\.counter) == [2, 3, 4])
        try account.confirm(run[2], fixed)
        #expect(account.slot?.unconfirmed == [])
        _ = try account.sign(account.next(run[2]), fixed)
    }

    /// A good manifest waits, then future ones and their correction: the good one is one step, the rest one correction.
    @Test func aCorrectionAfterAGoodWaitingManifestRepairsOnlyTheFutureOnes() throws {
        let today = SignerHarness.today
        let first = try account.confirmed(account.genesis())
        let good = try account.sign(account.next(first))
        let ahead = try account.sign(account.next(good), today.addingTimeInterval(30 * SignerHarness.day))
        let run = try account.correct(today.addingTimeInterval(600))
        #expect(run.prefix(2) == [good, ahead])
        try account.confirm(run[2], today.addingTimeInterval(600))
        #expect(account.slot?.unconfirmed == [])
    }
}
