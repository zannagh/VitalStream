import Foundation

/// Why the phone will not sign or confirm a manifest.
enum PhoneManifestSigningError: Error, Equatable {
    /// Another signed manifest still waits for the server's confirmation.
    case awaitingConfirmation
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
    /// There is no signing state for the account.
    case noSlot
}
