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

    private func waiting() throws -> [Data] {
        try PhoneManifestOutbox.waiting(userId: account.user, slots: account.slots)
    }

    private func after(_ counter: Int64) throws -> [Data] {
        try PhoneManifestOutbox.after(counter: counter, userId: account.user, slots: account.slots)
    }
}
