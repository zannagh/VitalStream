// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto;

/// <summary>
/// Names and domain-separation labels of encryption suite VS1. Every label is a distinct canonical field, so
/// values derived for one purpose can never be reused for another (for example, a stored credential verifier
/// cannot stand in for the credential's key-encryption key).
/// </summary>
public static class Vs1Suite
{
    /// <summary>The suite name, the first field of every VS1 canonical encoding.</summary>
    public const string Name = "VS1";

    /// <summary>AAD label of a sample payload.</summary>
    public const string SampleLabel = "sample";

    /// <summary>HPKE <c>info</c> label for sealing a data key to a group key.</summary>
    public const string DataKeyLabel = "dek";

    /// <summary>HKDF <c>info</c> label for the passphrase key-encryption key.</summary>
    public const string PassphraseLabel = "pw";

    /// <summary>HKDF <c>info</c> label for an API credential's key-encryption key.</summary>
    public const string CredentialKeyLabel = "kek";

    /// <summary>HKDF <c>info</c> label for an API credential's stored verifier.</summary>
    public const string CredentialVerifierLabel = "verify";

    /// <summary>Label of the old identity key's signature over a new identity key.</summary>
    public const string IdentityRotationLabel = "ik-rotate";

    /// <summary>Label of the data-key commitment: HKDF info for the commitment key and the HMAC message.</summary>
    public const string CommitmentLabel = "commit";

    /// <summary>AAD label of a key wrap stored in <c>key_wraps</c>.</summary>
    public const string WrapLabel = "wrap";

    /// <summary>AAD label of a private key (identity key or group key) sealed under the root key.</summary>
    public const string RootSealLabel = "rk-seal";

    /// <summary>HKDF <c>info</c> label for the recovery-code key-encryption key.</summary>
    public const string RecoveryLabel = "recovery";

    /// <summary>HPKE <c>info</c> label for a payload sealed to a device key.</summary>
    public const string DeviceLabel = "device";

    /// <summary>First field of a key manifest's signed body.</summary>
    public const string ManifestLabel = "manifest";

    /// <summary>Label of a phone-signed key manifest, followed by its version.</summary>
    public const string PhoneManifestLabel = "key-manifest";

    /// <summary>Label of a grant the identity key signs for a reader, followed by its version.</summary>
    public const string GrantLabel = "key-grant";

    /// <summary>HKDF <c>info</c> label of a browser reader's request-signing key.</summary>
    public const string ReaderAuthLabel = "reader-auth";

    /// <summary>Label of the message a browser reader signs for each sealed read.</summary>
    public const string ReaderRequestLabel = "reader-request";

    /// <summary>Label of the old identity key's signature over a key change in a phone-signed manifest.</summary>
    public const string KeyChangeLabel = "key-change";

    /// <summary>Label of the pinned phone's upload key's co-signature over a routine rotation, followed by its version.</summary>
    public const string KeyCoSignLabel = "key-cosign";

    /// <summary>Label of a private key the phone sealed under its root key.</summary>
    public const string KeySealLabel = "key-seal";

    /// <summary>Label of the root key the phone sealed under the recovery code.</summary>
    public const string RecoverySealLabel = "recovery-seal";

    /// <summary>Label of the recovery code's verifier, which the server keeps instead of the code.</summary>
    public const string RecoveryVerifierLabel = "recovery-verify";

    /// <summary>The label of a recovering phone's proof that it holds the recovery code (docs/phone-keys.md, recovery).</summary>
    public const string RecoveryProofLabel = "recovery-proof";

    /// <summary>The label of the pinned phone's signed removal of a passkey.</summary>
    public const string PasskeyRemovalLabel = "passkey-removal";

    /// <summary>The label of the pinned phone's signed retirement of a group's history under older epochs.</summary>
    public const string HistoryRetireLabel = "history-retire";

    /// <summary>The label of a write client's own signature over a write it asks for.</summary>
    public const string ClientWriteLabel = "client-write";

    /// <summary>The label of the pinned phone's signed handoff of its keys to a new phone.</summary>
    public const string PhoneHandoffLabel = "phone-handoff";

    /// <summary>The label of the owner's proof of the recovery code for a move to a new phone, bound to the handoff.</summary>
    public const string PhoneChangeProofLabel = "phone-change-proof";

    /// <summary>Label of the server's keys sealed to the phone at the move to phone keys, followed by its version.</summary>
    public const string KeyHandoffLabel = "key-handoff";

    /// <summary>Label of a public-key fingerprint, followed by the key's role.</summary>
    public const string FingerprintLabel = "fingerprint";

    /// <summary>Label of the queue-signing key's statement that a manifest was current at a given time.</summary>
    public const string SyncFreshnessLabel = "sync-fresh";

    /// <summary>Label of the queue-signing key's statement that the server holds no manifest for an account.</summary>
    public const string NoManifestLabel = "no-manifest";

    /// <summary>First field of an upload batch's content hash.</summary>
    public const string BatchLabel = "batch";

    /// <summary>Label of the queue-signing key's signature over a write-queue item.</summary>
    public const string WriteItemLabel = "write-item";
}
