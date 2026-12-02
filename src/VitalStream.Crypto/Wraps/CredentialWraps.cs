// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// An API credential's stored verifier and its wraps of group keys. Verifier and KEK come from the same secret
/// through HKDF with different <c>info</c> labels (<c>"verify"</c> and <c>"kek"</c>), so the verifier, which sits in
/// the database and its backups, gives no way to compute the KEK. A credential only ever wraps group keys: the
/// AAD names the group and its epoch, so a wrap cannot be moved to another group's row.
/// </summary>
public static class CredentialWraps
{
    public const int VerifierSize = 32;

    /// <summary>Computes <c>HKDF-SHA256(ikm = secret, salt = none, info = canon("VS1", "verify", credential_id))</c>.</summary>
    public static byte[] ComputeVerifier(ReadOnlySpan<byte> secret, Guid credentialId)
    {
        var verifier = new byte[VerifierSize];
        KekDerivation.FromCredential(secret, credentialId, verifier, Vs1Suite.CredentialVerifierLabel);
        return verifier;
    }

    /// <summary>Compares the presented secret's verifier with the stored one in constant time; false for a secret that is too short.</summary>
    public static bool VerifierMatches(ReadOnlySpan<byte> secret, Guid credentialId, ReadOnlySpan<byte> storedVerifier)
    {
        if (secret.Length < KekDerivation.MinCredentialSecretSize)
        {
            return false;
        }

        Span<byte> verifier = stackalloc byte[VerifierSize];
        KekDerivation.FromCredential(secret, credentialId, verifier, Vs1Suite.CredentialVerifierLabel);
        return CryptographicOperations.FixedTimeEquals(verifier, storedVerifier);
    }

    /// <summary>Wraps a group's X25519 private key for the credential.</summary>
    public static WrappedKey WrapGroupKey(Key groupKey, WrapHeader header, ReadOnlySpan<byte> secret, Guid credentialId, string group, long groupEpoch) =>
        WrapGroupKey(groupKey, header, secret, credentialId, group, groupEpoch, nonce: null);

    /// <summary>Unwraps a group key for one request. The result cannot be exported unless asked for; dispose it at request end.</summary>
    /// <exception cref="CryptographicException">The wrap does not open under this secret, row, group and epoch.</exception>
    public static Key UnwrapGroupKey(WrapHeader header, ReadOnlySpan<byte> secret, Guid credentialId, string group, long groupEpoch, WrappedKey wrapped, bool exportable = false)
    {
        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        Span<byte> raw = stackalloc byte[WrapAead.KeySize];
        try
        {
            KekDerivation.FromCredential(secret, credentialId, kek, Vs1Suite.CredentialKeyLabel);
            WrapAead.OpenWithKek(kek, Aad(header, group, groupEpoch), wrapped, raw);
            var parameters = new KeyCreationParameters { ExportPolicy = exportable ? KeyExportPolicies.AllowPlaintextExport : KeyExportPolicies.None };
            return Key.Import(KeyAgreementAlgorithm.X25519, raw, KeyBlobFormat.RawPrivateKey, in parameters);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    internal static WrappedKey WrapGroupKey(
        Key groupKey,
        WrapHeader header,
        ReadOnlySpan<byte> secret,
        Guid credentialId,
        string group,
        long groupEpoch,
        byte[]? nonce)
    {
        ArgumentNullException.ThrowIfNull(groupKey);
        if (groupKey.Algorithm != KeyAgreementAlgorithm.X25519)
        {
            throw new ArgumentException("A group key is an X25519 key.", nameof(groupKey));
        }

        Span<byte> kek = stackalloc byte[WrapAead.KeySize];
        Span<byte> raw = stackalloc byte[WrapAead.KeySize];
        try
        {
            var aad = Aad(header, group, groupEpoch);
            KekDerivation.FromCredential(secret, credentialId, kek, Vs1Suite.CredentialKeyLabel);
            if (!groupKey.TryExport(KeyBlobFormat.RawPrivateKey, raw, out var written) || written != raw.Length)
            {
                throw new CryptographicException("The group key could not be exported.");
            }

            return WrapAead.SealWithKek(kek, salt: null, aad, raw, nonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    internal static byte[] Aad(WrapHeader header, string group, long groupEpoch)
    {
        if (group is null || !Vs1TypeGroups.Groups.Contains(group))
        {
            throw new ArgumentException("Unknown group.", nameof(group));
        }

        return WrapAad.Build(header, WrapAad.CredentialKind, group, groupEpoch, KdfParameters.HkdfField, string.Empty);
    }
}
