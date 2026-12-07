import Foundation

/// The owner's "yes, this account was reset". The phone never sets a slot aside on its own: a server can claim a reset it
/// never did. It exists only after device-owner authentication succeeded (`afterOwnerAuthentication`, through the app's
/// `OwnerAuthenticating`, Face ID, Touch ID or the passcode), so "after Face ID" holds by type. It covers that account
/// for 10 minutes from the answer, by the phone's clock.
public struct OwnerResetConfirmation: Equatable, Sendable {
    static let windowMs: Int64 = 600_000

    let userId: UUID
    let confirmedAtMs: Int64

    private init(userId: UUID, confirmedAtMs: Int64) {
        self.userId = userId
        self.confirmedAtMs = confirmedAtMs
    }

    /// Asks the owner with `reason`, a text that names the account and says it was reset; nil unless they authenticated.
    public static func afterOwnerAuthentication(
        userId: UUID, reason: String, authenticator: any OwnerAuthenticating, now: @Sendable () -> Date = { Date() }
    ) async -> OwnerResetConfirmation? {
        guard await authenticator.authenticate(reason: reason) else {
            return nil
        }
        return OwnerResetConfirmation(userId: userId, confirmedAtMs: Int64(now().timeIntervalSince1970 * 1000))
    }

    func covers(_ userId: UUID, nowMs: Int64) -> Bool {
        let age = nowMs - confirmedAtMs
        return userId == self.userId && confirmedAtMs >= 1 && age >= 0 && age <= Self.windowMs
    }

    #if DEBUG
    /// For tests only; not built into a release app.
    init(testingOnly userId: UUID, confirmedAtMs: Int64) {
        self.init(userId: userId, confirmedAtMs: confirmedAtMs)
    }
    #endif
}
