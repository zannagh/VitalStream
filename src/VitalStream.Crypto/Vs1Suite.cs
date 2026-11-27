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
}
