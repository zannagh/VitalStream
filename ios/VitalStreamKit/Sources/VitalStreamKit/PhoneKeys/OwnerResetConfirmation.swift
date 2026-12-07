import Foundation
import LocalAuthentication

/// The owner's "yes, this account was reset". The phone never sets a slot aside on its own: a server can claim a reset it
/// never did. It exists only after an `LAContext` evaluation of device-owner authentication (Face ID, Touch ID or the
/// passcode) succeeded for a reason that names the account, so "after Face ID" holds by type. It covers that account for
/// 10 minutes from the answer, by the phone's clock.
public struct OwnerResetConfirmation: Equatable, Sendable {
    static let windowMs: Int64 = 600_000

    let userId: UUID
    let confirmedAtMs: Int64

    private init(userId: UUID, confirmedAtMs: Int64) {
        self.userId = userId
        self.confirmedAtMs = confirmedAtMs
    }

    /// Asks the owner with `reason`, which must name the account as the screen shows it (`accountName`, such as the
    /// server and the sign-in name) and say it was reset. Nil when the reason does not name it, before anything is asked,
    /// or unless the owner authenticated.
    @MainActor
    public static func afterOwnerAuthentication(
        userId: UUID, accountName: String, reason: String, context: LAContext = LAContext(),
        now: @Sendable () -> Date = { Date() }
    ) async -> OwnerResetConfirmation? {
        guard namesAccount(reason, accountName) else {
            return nil
        }
        guard (try? await context.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) == true else {
            return nil
        }
        return OwnerResetConfirmation(userId: userId, confirmedAtMs: Int64(now().timeIntervalSince1970 * 1000))
    }

    static func namesAccount(_ reason: String, _ accountName: String) -> Bool {
        !accountName.trimmingCharacters(in: .whitespaces).isEmpty && reason.contains(accountName)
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
