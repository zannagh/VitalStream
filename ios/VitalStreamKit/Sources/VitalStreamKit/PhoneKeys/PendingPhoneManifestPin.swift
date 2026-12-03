import Foundation

/// The pin of a change the owner must confirm on this device. It does not expose the pin, so it cannot be stored by
/// accident: only `confirmedByOwner()` releases it, after device-owner authentication.
public struct PendingPhoneManifestPin: Sendable {
    private let pin: PhoneManifestPin

    init(pin: PhoneManifestPin) {
        self.pin = pin
    }

    public func identityFingerprint() throws -> Data {
        try Fingerprint.of(pin.identityKey, role: .phoneIdentity)
    }

    public func confirmedByOwner() -> PhoneManifestPin {
        pin
    }
}
