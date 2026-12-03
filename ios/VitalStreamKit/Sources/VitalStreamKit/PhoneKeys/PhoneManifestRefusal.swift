import Foundation

/// Why a phone-signed manifest was refused. The raw values are the reasons in the shared test vectors.
public enum PhoneManifestRefusal: String, Error, Equatable, Sendable {
    /// Not well formed, not canonical, or a field breaks a rule.
    case malformed
    /// The right label with a version this build does not know.
    case unknownVersion = "unknown_version"
    /// A manifest in the server-key format where a phone-signed one is required.
    case downgrade
    /// It names another account.
    case wrongUser = "wrong_user"
    /// It was signed more than one day ahead of the clock.
    case clockAhead = "clock_ahead"
    /// The identity key's signature is invalid.
    case badSignature = "bad_signature"
    /// The previous identity key's signature over the key change is invalid.
    case badCrossSignature = "bad_cross_signature"
    /// At first use, the identity key is not the one the owner showed.
    case fingerprintMismatch = "fingerprint_mismatch"
    /// Older than, or different from, what is already known at that counter.
    case rollback
    /// One or more manifests in between are missing.
    case gap
    /// It does not follow from the pinned manifest.
    case brokenChain = "broken_chain"
    /// A group key goes back, changes within its epoch, or is kept where it must be new.
    case groupRollback = "group_rollback"
}
