import Foundation

/// What the owner is asked before the phone signs: the date it will sign with, why it asks, for which manifest and for
/// what. The app shows it and, after device-owner authentication and "yes", calls `answered`.
public struct TimeQuestion: Equatable, Sendable {
    public enum Purpose: Equatable, Sendable {
        /// Signing an ordinary manifest.
        case signing
        /// Signing a time correction.
        case correction
    }

    public let purpose: Purpose
    /// The date shown.
    public let shownAtMs: Int64
    public let reasons: [SigningTimeReason]
    /// The counter of the manifest to sign.
    public let counter: Int64
    /// The phone's clock when it asked.
    public let askedAtMs: Int64

    /// The owner said yes now, by the phone's clock.
    public func answered(atMs: Int64) -> OwnerTimeConfirmation {
        OwnerTimeConfirmation(question: self, confirmedAtMs: atMs)
    }
}
