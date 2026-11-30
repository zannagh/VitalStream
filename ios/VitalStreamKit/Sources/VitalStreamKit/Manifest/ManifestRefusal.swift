import Foundation

/// Why a key manifest was refused. Each case names a rule, never key material. Any refusal stops upload until the
/// owner confirms on the device.
public enum ManifestRefusal: Error, Equatable, Sendable {
    /// Not a well-formed signed manifest, or a field breaks a rule (sizes, ranges, key rules, group order).
    case malformed
    /// The manifest names another user than the paired one.
    case wrongUser
    /// The counter is more than one day ahead of the phone's clock.
    case counterAhead
    /// The identity key's signature over the body is invalid.
    case badSignature
    /// The previous identity key's cross-signature is invalid.
    case badCrossSignature
    /// At first pairing, the keys do not match the fingerprints from the QR code or the user's confirmation.
    case fingerprintMismatch
    /// Same identity key, but the counter did not increase or the key epoch changed.
    case rollback
    /// A new identity key without a valid cross-signature from the pinned key into the next key epoch.
    case brokenChain
}
