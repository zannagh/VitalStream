import Foundation

/// A verified manifest, what to do with it, and the pin that goes with it.
public struct ManifestCheck: Sendable {
    public let manifest: KeyManifest
    public let outcome: ManifestOutcome
    /// The pin to store now: set for `accepted` and `identityRotated`, nil while the owner must confirm.
    public let pin: ManifestPin?
    /// Set only for `needsConfirmation`: the pin to store once the owner confirmed on this device.
    public let pendingPin: PendingManifestPin?

    init(manifest: KeyManifest, outcome: ManifestOutcome, pin: ManifestPin) {
        self.manifest = manifest
        self.outcome = outcome
        if outcome == .needsConfirmation {
            self.pin = nil
            self.pendingPin = PendingManifestPin(pin: pin)
        } else {
            self.pin = pin
            self.pendingPin = nil
        }
    }
}
