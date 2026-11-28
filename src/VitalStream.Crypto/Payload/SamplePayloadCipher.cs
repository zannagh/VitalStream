// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.Payload;

/// <summary>
/// Encrypts sample payloads with ChaCha20-Poly1305 under a data key, bound to the sample's plaintext columns and
/// the data key's group and commitment tag. The sealed box is <c>nonce (12) || ciphertext || tag (16)</c>, the same
/// layout as CryptoKit's <c>ChaChaPoly.SealedBox.combined</c>. Nonces are random; a data key covers one upload
/// batch and at most <see cref="DataKey.MaxSeals"/> seals. A sample whose type is not in the data key's group, or
/// whose user differs from the data key's, is refused before any cryptography runs.
/// </summary>
public static class SamplePayloadCipher
{
    public const int NonceSize = 12;

    public const int TagSize = 16;

    /// <summary>Payloads are padded to a multiple of this before sealing, so a ciphertext is that multiple plus the tag.</summary>
    public const int PaddingBucketSize = PayloadPadding.BucketSize;

    private const string OpenFailed = "The sample payload failed authentication.";

    private static readonly AeadAlgorithm Aead = AeadAlgorithm.ChaCha20Poly1305;

    public static byte[] Seal(DataKey dataKey, SampleAad aad, ReadOnlySpan<byte> payload)
    {
        Span<byte> nonce = stackalloc byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);
        return Seal(dataKey, aad, payload, nonce);
    }

    /// <summary>Opens a sealed sample payload and removes its padding.</summary>
    /// <exception cref="CryptographicException">The sample does not belong to this data key, fails authentication or is malformed.</exception>
    public static byte[] Open(DataKey dataKey, SampleAad aad, ReadOnlySpan<byte> sealedBox)
    {
        if (!BelongsTo(dataKey, aad))
        {
            throw new CryptographicException("The sample does not belong to this data key's user and group.");
        }

        var paddedLength = sealedBox.Length - NonceSize - TagSize;
        if (paddedLength < PayloadPadding.BucketSize || paddedLength % PayloadPadding.BucketSize != 0)
        {
            throw new CryptographicException(OpenFailed);
        }

        var padded = new byte[paddedLength];
        try
        {
            var aadBytes = aad.ToBytes(dataKey.Context.Group, dataKey.CommitTag);
            if (!Aead.Decrypt(dataKey.Key, sealedBox[..NonceSize], aadBytes, sealedBox[NonceSize..], padded))
            {
                throw new CryptographicException(OpenFailed);
            }

            return padded.AsSpan(0, PayloadPadding.UnpaddedLength(padded)).ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(padded);
        }
    }

    /// <summary>Seals with a caller-chosen nonce. Only test vectors use this; a nonce must never repeat under one key.</summary>
    internal static byte[] Seal(DataKey dataKey, SampleAad aad, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> nonce)
    {
        if (!BelongsTo(dataKey, aad))
        {
            throw new ArgumentException("The sample does not belong to this data key's user and group.", nameof(aad));
        }

        dataKey.CountSeal();
        var padded = new byte[PayloadPadding.PaddedLength(payload.Length)];
        try
        {
            PayloadPadding.Pad(payload, padded);
            return SealPadded(dataKey.Key, aad.ToBytes(dataKey.Context.Group, dataKey.CommitTag), padded, nonce);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(padded);
        }
    }

    /// <summary>Seals already padded bytes under raw AAD. Test vectors use it to build inputs that must fail.</summary>
    internal static byte[] SealPadded(Key key, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> padded, ReadOnlySpan<byte> nonce)
    {
        var sealedBox = new byte[NonceSize + padded.Length + TagSize];
        nonce.CopyTo(sealedBox);
        Aead.Encrypt(key, nonce, aad, padded, sealedBox.AsSpan(NonceSize));
        return sealedBox;
    }

    private static bool BelongsTo(DataKey dataKey, SampleAad aad)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        ArgumentNullException.ThrowIfNull(aad);
        ArgumentNullException.ThrowIfNull(aad.Type);
        return aad.UserId == dataKey.Context.UserId
            && Vs1TypeGroups.TryGetGroup(aad.Type, out var group)
            && string.Equals(group, dataKey.Context.Group, StringComparison.Ordinal);
    }
}
