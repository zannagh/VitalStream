import Foundation

/// The owner's "yes, this date is right", after device-owner authentication, for exactly the date and reasons shown.
struct OwnerTimeConfirmation: Equatable, Sendable {
    /// A date shown longer ago than this must be asked again.
    static let maxAgeMs: Int64 = 600_000

    let atMs: Int64
    let reasons: [SigningTimeReason]

    func covers(atMs now: Int64, _ asked: [SigningTimeReason]) -> Bool {
        asked.allSatisfy(reasons.contains) && now >= 1 && atMs >= 1 && abs(now - atMs) <= Self.maxAgeMs
    }
}
