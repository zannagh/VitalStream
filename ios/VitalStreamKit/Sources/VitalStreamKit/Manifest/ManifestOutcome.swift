import Foundation

/// The result of a manifest that passed every check.
public enum ManifestOutcome: Equatable, Sendable {
    /// Same identity key and key epoch with a higher counter, the identical manifest again, or a first pairing.
    case accepted
    /// A new identity key cross-signed by the pinned one: re-pin and tell the owner with a local notification.
    case identityRotated
    /// A cross-signed rotation marked for cause: stop and ask the owner before re-pinning.
    case needsConfirmation
}
