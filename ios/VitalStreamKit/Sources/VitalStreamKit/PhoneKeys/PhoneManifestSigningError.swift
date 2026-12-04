import Foundation

/// Why the phone will not sign or confirm a manifest.
enum PhoneManifestSigningError: Error, Equatable {
    /// A different manifest with this counter already waits for the server's confirmation.
    case awaitingConfirmation
    /// 16 manifests already wait for the server's confirmation.
    case tooManyWaiting
    /// The owner must say whether this date is right. Show the question, then sign again with the answer.
    case askOwner(TimeQuestion)
    /// The last manifest is future-dated: only a time correction may be signed.
    case needsCorrection
    /// There is no future-dated manifest to correct.
    case nothingToCorrect
    /// The phone's clock cannot be used.
    case clockUnusable
    /// Signing would leave more future-dated manifests than one correction may repair. Correct the clock first.
    case tooManyFuture
    /// The server confirmed a manifest this phone does not have waiting.
    case notWaiting
    /// The server lost more confirmed manifests than the phone keeps. Only a new phone set-up can go on.
    case cannotResend
    /// There is no signing state for the account.
    case noSlot
}
