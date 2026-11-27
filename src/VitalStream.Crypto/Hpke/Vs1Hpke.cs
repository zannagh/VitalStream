// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.Hpke;

/// <summary>
/// Single-shot HPKE (RFC 9180) in base mode with DHKEM(X25519, HKDF-SHA256), HKDF-SHA256 and ChaCha20Poly1305.
/// X25519 and the AEAD come from libsodium through NSec, HKDF from the .NET base library.
/// </summary>
public static class Vs1Hpke
{
    public const int EncapsulatedKeySize = 32;

    public const int TagSize = 16;

    private static readonly KeyAgreementAlgorithm Kem = KeyAgreementAlgorithm.X25519;

    public static HpkeSealed Seal(PublicKey recipient, ReadOnlySpan<byte> info, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext)
    {
        using var ephemeral = Key.Create(Kem);
        return Seal(recipient, info, aad, plaintext, ephemeral);
    }

    /// <summary>Opens into <paramref name="plaintext"/>, which must be exactly the ciphertext length minus the tag.</summary>
    /// <exception cref="CryptographicException">The input is malformed or fails authentication.</exception>
    public static void Open(
        Key recipient,
        ReadOnlySpan<byte> encapsulatedKey,
        ReadOnlySpan<byte> info,
        ReadOnlySpan<byte> aad,
        ReadOnlySpan<byte> ciphertext,
        Span<byte> plaintext)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        RequireX25519(recipient.Algorithm, nameof(recipient));
        if (encapsulatedKey.Length != EncapsulatedKeySize
            || ciphertext.Length < TagSize
            || plaintext.Length != ciphertext.Length - TagSize
            || !PublicKey.TryImport(Kem, encapsulatedKey, KeyBlobFormat.RawPublicKey, out var ephemeral))
        {
            throw new CryptographicException("HPKE decryption failed.");
        }

        var recipientBytes = recipient.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        Span<byte> sharedSecret = stackalloc byte[HpkeKdf.HashSize];
        try
        {
            DeriveSharedSecret(recipient, ephemeral!, encapsulatedKey, recipientBytes, sharedSecret);
            using var context = HpkeContext.FromSharedSecret(sharedSecret, info);
            if (!context.Open(aad, ciphertext, plaintext))
            {
                throw new CryptographicException("HPKE decryption failed.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    /// <summary>Seals with a caller-chosen ephemeral key. Only test vectors use this.</summary>
    internal static HpkeSealed Seal(
        PublicKey recipient,
        ReadOnlySpan<byte> info,
        ReadOnlySpan<byte> aad,
        ReadOnlySpan<byte> plaintext,
        Key ephemeral)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        RequireX25519(recipient.Algorithm, nameof(recipient));
        var enc = ephemeral.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var recipientBytes = recipient.Export(KeyBlobFormat.RawPublicKey);
        Span<byte> sharedSecret = stackalloc byte[HpkeKdf.HashSize];
        try
        {
            DeriveSharedSecret(ephemeral, recipient, enc, recipientBytes, sharedSecret);
            using var context = HpkeContext.FromSharedSecret(sharedSecret, info);
            return new HpkeSealed(enc, context.Seal(aad, plaintext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
        }
    }

    /// <summary>
    /// RFC 9180 §4.1 DHKEM shared secret: <c>ExtractAndExpand(DH(sk, pk), enc || pkR)</c>. libsodium rejects an
    /// all-zero DH output (a low-order peer key), as §7.1.4 requires.
    /// </summary>
    internal static void DeriveSharedSecret(
        Key privateKey,
        PublicKey peer,
        ReadOnlySpan<byte> enc,
        ReadOnlySpan<byte> recipient,
        Span<byte> sharedSecret)
    {
        Span<byte> dh = stackalloc byte[Kem.SharedSecretSize];
        Span<byte> prk = stackalloc byte[HpkeKdf.HashSize];
        Span<byte> kemContext = stackalloc byte[enc.Length + recipient.Length];
        try
        {
            var exportable = new SharedSecretCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
            using (var agreed = Kem.Agree(privateKey, peer, in exportable)
                ?? throw new CryptographicException("HPKE key agreement failed."))
            {
                if (!agreed.TryExport(SharedSecretBlobFormat.RawSharedSecret, dh, out var written) || written != dh.Length)
                {
                    throw new CryptographicException("HPKE key agreement failed.");
                }
            }

            enc.CopyTo(kemContext);
            recipient.CopyTo(kemContext[enc.Length..]);
            HpkeKdf.LabeledExtract(HpkeKdf.KemSuiteId, [], "eae_prk"u8, dh, prk);
            HpkeKdf.LabeledExpand(HpkeKdf.KemSuiteId, prk, "shared_secret"u8, kemContext, sharedSecret);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dh);
            CryptographicOperations.ZeroMemory(prk);
        }
    }

    private static void RequireX25519(Algorithm algorithm, string parameterName)
    {
        if (algorithm != Kem)
        {
            throw new ArgumentException("The key is not an X25519 key.", parameterName);
        }
    }
}
