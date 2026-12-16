/// The items a pairing keeps. All stay on this device.
public enum CredentialSlot: String, CaseIterable, Sendable {
    /// The private X25519 device key.
    case deviceKey = "device-key"
    /// The current 32-byte device secret.
    case deviceSecret = "device-secret"
    /// The next secret, stored before it is first sent (two-phase rotation).
    case pendingSecret = "pending-secret"
    /// The hash of the pending secret once the server acknowledged its proposal.
    case pendingAcknowledged = "pending-acknowledged"
    /// The server, device id and pinned fingerprints. Not secret, but whoever changes it moves the pins.
    case pairing
    /// The pin of the last accepted key manifest. Not secret, but whoever changes it moves the pin.
    case manifestPin = "manifest-pin"
    /// The setup or recovery code of an enrollment whose answer has not arrived, so a retry reuses the same key and secret.
    case enrollment
    /// Present once an install has run; never wiped, so a reinstall can be told from a start (`InstallMarker`).
    case installMarker = "install-marker"
}
