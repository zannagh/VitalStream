import Foundation

/// A verified phone-signed manifest and what to do with it.
public struct PhoneManifestCheck: Sendable {
    public let manifest: PhoneManifest
    public let outcome: ManifestOutcome
    /// The pin to store now; nil while the owner must confirm.
    public let pin: PhoneManifestPin?
    /// Set only for `needsConfirmation`.
    public let pendingPin: PendingPhoneManifestPin?

    init(manifest: PhoneManifest, outcome: ManifestOutcome, pin: PhoneManifestPin) {
        self.manifest = manifest
        self.outcome = outcome
        self.pin = outcome == .needsConfirmation ? nil : pin
        self.pendingPin = outcome == .needsConfirmation ? PendingPhoneManifestPin(pin: pin) : nil
    }
}
