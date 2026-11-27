// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.Payload;

/// <summary>
/// Encrypts sample payloads with ChaCha20-Poly1305 under a data key, bound to the sample's plaintext columns.
/// The sealed box is <c>nonce (12) || ciphertext || tag (16)</c>, the same layout as CryptoKit's
/// <c>ChaChaPoly.SealedBox.combined</c>. Nonces are random; a data key covers one upload batch only.
/// </summary>
public static class SamplePayloadCipher
{
    public const int NonceSize = 12;

    public const int TagSize = 16;

    private static readonly AeadAlgorithm Aead = AeadAlgorithm.ChaCha20Poly1305;

    public static byte[] Seal(Key dataKey, SampleAad aad, ReadOnlySpan<byte> payload)
    {
        Span<byte> nonce = stackalloc byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);
        return Seal(dataKey, aad, payload, nonce);
    }

    public static byte[] Open(Key dataKey, SampleAad aad, ReadOnlySpan<byte> sealedBox)
    {
        Validate(dataKey, aad);
        if (sealedBox.Length < NonceSize + PayloadPadding.BucketSize + TagSize)
        {
            throw new CryptographicException("The sample payload failed authentication.");
        }

        var padded = new byte[sealedBox.Length - NonceSize - TagSize];
        try
        {
            if (!Aead.Decrypt(dataKey, sealedBox[..NonceSize], aad.ToBytes(), sealedBox[NonceSize..], padded))
            {
                throw new CryptographicException("The sample payload failed authentication.");
            }

            return padded.AsSpan(0, PayloadPadding.UnpaddedLength(padded)).ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(padded);
        }
    }

    /// <summary>Seals with a caller-chosen nonce. Only test vectors use this; a nonce must never repeat under one key.</summary>
    internal static byte[] Seal(Key dataKey, SampleAad aad, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> nonce)
    {
        Validate(dataKey, aad);
        var padded = new byte[PayloadPadding.PaddedLength(payload.Length)];
        try
        {
            PayloadPadding.Pad(payload, padded);
            var sealedBox = new byte[NonceSize + padded.Length + TagSize];
            nonce.CopyTo(sealedBox);
            Aead.Encrypt(dataKey, nonce, aad.ToBytes(), padded, sealedBox.AsSpan(NonceSize));
            return sealedBox;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(padded);
        }
    }

    private static void Validate(Key dataKey, SampleAad aad)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        ArgumentNullException.ThrowIfNull(aad);
        if (dataKey.Algorithm != Aead)
        {
            throw new ArgumentException("The data key is not a ChaCha20-Poly1305 key.", nameof(dataKey));
        }
    }
}
