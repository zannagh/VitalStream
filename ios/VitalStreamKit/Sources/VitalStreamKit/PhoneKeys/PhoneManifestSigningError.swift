import Foundation

/// Why the phone will not sign or confirm a manifest.
enum PhoneManifestSigningError: Error, Equatable {
    /// Another signed manifest still waits for the server's confirmation.
    case awaitingConfirmation
    /// The server confirmed a manifest this phone does not have waiting.
    case notWaiting
    /// There is no signing state for the account.
    case noSlot
}
