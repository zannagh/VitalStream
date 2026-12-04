import Foundation

import Testing
@testable import VitalStreamKit

/// Sending again never signs again: the same bytes come back after a crash or a lost upload.
struct PhoneManifestOutboxTests {
    private let account = SignerHarness()

    @Test func theWaitingBytesComeBackAfterACrash() throws {
        let first = try account.confirmed(account.genesis())
        let second = try account.sign(account.next(first))
        let third = try account.sign(account.next(second))
        #expect(try waiting() == [second, third])
        try account.confirm(third)
        #expect(try waiting() == [])
    }

    /// The server confirmed manifests, then lost them: the phone sends the same bytes again, the waiting ones after them.
    @Test func lostManifestsAreSentAgainUnchanged() throws {
        var signed = [try account.confirmed(account.genesis())]
        for _ in 2...4 {
            signed.append(try account.confirmed(account.next(signed[signed.count - 1])))
        }
        signed.append(try account.sign(account.next(signed[3])))
        #expect(try after(1) == Array(signed[1...]))
        #expect(try after(3) == Array(signed[3...]))
        #expect(try after(5) == [])
        #expect(account.slot?.sent == Array(signed[0...3]))
    }

    /// The phone keeps the last 17 confirmed manifests: as many as a correction may need. More lost needs a new set-up.
    @Test func moreThanSeventeenLostCannotBeSentAgain() throws {
        var last = try account.confirmed(account.genesis())
        for _ in 2...20 {
            last = try account.confirmed(account.next(last))
        }
        #expect(account.slot?.sent.count == 17)
        #expect(try after(3).count == 17)
        #expect(throws: PhoneManifestSigningError.cannotResend) { try after(2) }
    }

    /// A correction and the future-dated manifests before it are sent again as they were signed: never re-dated.
    @Test func aCorrectedRunIsSentAgainAsSigned() throws {
        let today = SignerHarness.today
        let first = try account.confirmed(account.genesis())
        let ahead = try account.sign(account.next(first), today.addingTimeInterval(30 * SignerHarness.day))
        let run = try account.correct(today.addingTimeInterval(600))
        try account.confirm(run[1], today.addingTimeInterval(600))
        #expect(run == [ahead, run[1]])
        #expect(try after(1) == run)
    }

    /// After a crash with a good and a future-dated manifest waiting, only the good one is sent: the future one goes with
    /// its correction, as confirmGoodFirst says.
    @Test func aFutureManifestIsSentOnlyWithItsCorrection() throws {
        let today = SignerHarness.today
        let first = try account.confirmed(account.genesis())
        let good = try account.sign(account.next(first))
        let ahead = try account.sign(account.next(good), today.addingTimeInterval(30 * SignerHarness.day))
        #expect(try waiting() == [good])
        #expect(try after(1) == [good])
        #expect(throws: PhoneManifestSigningError.confirmGoodFirst([good])) { try account.correct(today) }
        try account.confirm(good)
        #expect(try waiting() == [])
        let run = try account.correct(today)
        #expect(run.first == ahead)
        #expect(try waiting() == run)
        #expect(try after(2) == run)
    }

    /// The server lost a confirmed manifest while the phone's clock fell back more than a day: it gets it again at once,
    /// as it took it once under its own clock.
    @Test func confirmedManifestsGoAgainWhateverThePhoneClock() throws {
        let first = try account.confirmed(account.genesis())
        let second = try account.confirmed(account.next(first))
        #expect(try after(1, SignerHarness.today.addingTimeInterval(-3 * SignerHarness.day)) == [second])
    }

    private func waiting(_ now: Date = SignerHarness.today) throws -> [Data] {
        try PhoneManifestOutbox.waiting(userId: account.user, slots: account.slots, now: now)
    }

    private func after(_ counter: Int64, _ now: Date = SignerHarness.today) throws -> [Data] {
        try PhoneManifestOutbox.after(counter: counter, userId: account.user, slots: account.slots, now: now)
    }
}
