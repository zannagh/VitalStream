import Foundation

/// Names and domain-separation labels of encryption suite VS1, the same strings the server uses. Every label is its
/// own canonical field, so a value derived for one purpose can never stand in for another.
public enum VS1 {
    /// The suite name, the first field of every VS1 canonical encoding.
    public static let name = "VS1"

    /// AAD label of a sample payload.
    public static let sampleLabel = "sample"

    /// HPKE `info` label for sealing a data key to a group key.
    public static let dataKeyLabel = "dek"

    /// HKDF `info` label for the passphrase key-encryption key.
    public static let passphraseLabel = "pw"

    /// HKDF `info` label for an API credential's key-encryption key.
    public static let credentialKeyLabel = "kek"

    /// HKDF `info` label for an API credential's stored verifier.
    public static let credentialVerifierLabel = "verify"

    /// Label of the old identity key's signature over a new identity key.
    public static let identityRotationLabel = "ik-rotate"

    /// Label of the data-key commitment: HKDF info for the commitment key and the HMAC message.
    public static let commitmentLabel = "commit"

    /// AAD label of a key wrap.
    public static let wrapLabel = "wrap"

    /// AAD label of a private key sealed under the root key.
    public static let rootSealLabel = "rk-seal"

    /// HKDF `info` label for the recovery-code key-encryption key.
    public static let recoveryLabel = "recovery"

    /// HPKE `info` label for a payload sealed to a device key.
    public static let deviceLabel = "device"

    /// First field of a key manifest's signed body (after the suite name).
    public static let manifestLabel = "manifest"

    /// Label of a phone-signed key manifest, followed by its version.
    public static let phoneManifestLabel = "key-manifest"

    /// Label of a grant the identity key signs for a reader, followed by its version.
    public static let grantLabel = "key-grant"

    /// Label of the old identity key's signature over a key change in a phone-signed manifest.
    public static let keyChangeLabel = "key-change"

    /// Label of the pinned phone's upload key's co-signature over a routine rotation, followed by its version.
    public static let keyCoSignLabel = "key-cosign"

    /// Label of a private key the phone sealed under its root key.
    public static let keySealLabel = "key-seal"

    /// Label of the root key the phone sealed under the recovery code.
    public static let recoverySealLabel = "recovery-seal"

    /// Label of the recovery code's verifier, which the server keeps instead of the code.
    public static let recoveryVerifierLabel = "recovery-verify"
    public static let recoveryProofLabel = "recovery-proof"
    /// The label of the pinned phone's signed removal of a passkey.
    public static let passkeyRemovalLabel = "passkey-removal"
    /// The pinned phone's signed retirement of a group's history under older epochs.
    public static let historyRetireLabel = "history-retire"
    /// A write client's own signature over a write it asks for.
    public static let clientWriteLabel = "client-write"
    /// The label of the pinned phone's signed handoff of its keys to a new phone.
    public static let phoneHandoffLabel = "phone-handoff"
    /// The label of the owner's proof of the recovery code for a move to a new phone, bound to the handoff.
    public static let phoneChangeProofLabel = "phone-change-proof"

    /// Label of the server's keys sealed to the phone at the move to phone keys, followed by its version.
    public static let keyHandoffLabel = "key-handoff"
    /// The HPKE info label of the old phone's upload key sealed to a new phone's QR code.
    public static let phoneHandoffSealLabel = "phone-handoff-seal"
    /// The fingerprint label of the comparison words over a new phone's QR code.
    public static let phoneHandoffWordsLabel = "phone-handoff-words"

    /// Label of a public-key fingerprint, followed by the key's role.
    public static let fingerprintLabel = "fingerprint"

    /// Label of the queue-signing key's signature over a write-queue item.
    public static let writeItemLabel = "write-item"

    /// Label of the queue-signing key's statement that a manifest is current.
    public static let syncFreshnessLabel = "sync-fresh"

    /// Label of the queue-signing key's statement that the server holds no manifest for an account.
    public static let noManifestLabel = "no-manifest"

    /// Label of an upload batch's content hash.
    public static let batchLabel = "batch"
}
