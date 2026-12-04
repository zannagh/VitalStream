import Foundation

/// The owner's "yes, this date is right", after device-owner authentication: for one purpose, the date shown and the
/// reasons shown. It counts for 10 minutes by the device's clock from when the owner said yes, never longer.
struct OwnerTimeConfirmation: Equatable, Sendable {
    enum Purpose: Equatable, Sendable {
        /// Signing an ordinary manifest at the shown date.
        case signing
        /// Signing a time correction at the shown date.
        case correction
    }

    static let maxAgeMs: Int64 = 600_000

    let purpose: Purpose
    /// The date the owner was shown.
    let shownAtMs: Int64
    let reasons: [SigningTimeReason]
    /// The device's clock when the owner said yes.
    let confirmedAtMs: Int64

    func covers(_ purpose: Purpose, atMs: Int64, _ asked: [SigningTimeReason], nowMs: Int64) -> Bool {
        let age = nowMs - confirmedAtMs
        return purpose == self.purpose && asked.allSatisfy(reasons.contains) && shownAtMs == atMs
            && confirmedAtMs >= 1 && nowMs >= 1 && age >= 0 && age <= Self.maxAgeMs
    }
}
