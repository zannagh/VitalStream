import Foundation

/// The owner's "yes, this account was reset", which the app records only after device-owner authentication (Face ID,
/// Touch ID or the passcode) on a screen that named the account. The phone never sets a slot aside on its own: a server
/// can claim a reset it never did. It covers that account for 10 minutes from the answer, by the phone's clock.
struct OwnerResetConfirmation: Equatable, Sendable {
    static let windowMs: Int64 = 600_000

    let userId: UUID
    let confirmedAtMs: Int64

    func covers(_ userId: UUID, nowMs: Int64) -> Bool {
        let age = nowMs - confirmedAtMs
        return userId == self.userId && confirmedAtMs >= 1 && age >= 0 && age <= Self.windowMs
    }
}
