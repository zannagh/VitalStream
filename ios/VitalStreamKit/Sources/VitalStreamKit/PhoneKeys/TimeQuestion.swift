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
    /// The date shown as today.
    public let shownAtMs: Int64
    /// The date the manifest will carry. For a correction it may be the last good manifest's later time, shown apart from
    /// today; otherwise it is the date shown.
    public let datedAtMs: Int64
    public let reasons: [SigningTimeReason]
    /// The counter of the manifest to sign.
    public let counter: Int64
    /// The phone's clock when it asked.
    public let askedAtMs: Int64
    /// SHA-256 of the manifest to sign, with its time and the previous key's signature left out: those are set when signing.
    public let manifestDigest: Data

    public init(
        purpose: Purpose, shownAtMs: Int64, reasons: [SigningTimeReason], counter: Int64, askedAtMs: Int64, manifestDigest: Data = Data(),
        datedAtMs: Int64? = nil
    ) {
        self.purpose = purpose
        self.shownAtMs = shownAtMs
        self.datedAtMs = datedAtMs ?? shownAtMs
        self.reasons = reasons
        self.counter = counter
        self.askedAtMs = askedAtMs
        self.manifestDigest = manifestDigest
    }

    /// The owner said yes now, by the phone's clock.
    public func answered(atMs: Int64) -> OwnerTimeConfirmation {
        OwnerTimeConfirmation(question: self, confirmedAtMs: atMs)
    }
}
