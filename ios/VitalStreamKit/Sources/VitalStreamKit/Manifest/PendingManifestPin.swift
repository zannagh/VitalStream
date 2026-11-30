import Foundation

/// The pin of a for-cause rotation, held back until the owner confirms on this device. It is not `Codable` and does not
/// expose the pin, so it cannot be stored by accident: only `confirmedByOwner()` turns it into a `ManifestPin`, and the
/// caller calls it after device-owner authentication and "this was me".
public struct PendingManifestPin: Sendable {
    private let pin: ManifestPin

    init(pin: ManifestPin) {
        self.pin = pin
    }

    /// The new identity key's fingerprint, for the confirmation screen (old and new fingerprint side by side).
    public func identityFingerprint() throws -> Data {
        try Fingerprint.of(pin.identityKey, role: .identity)
    }

    /// The pin to store, once the owner has confirmed the key change.
    public func confirmedByOwner() -> ManifestPin {
        pin
    }
}
