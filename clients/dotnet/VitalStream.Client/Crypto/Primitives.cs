// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Client.Crypto;

/// <summary>The symmetric primitives of suite VS1: HKDF-SHA256 and ChaCha20-Poly1305.</summary>
internal static class Primitives
{
    public const int NonceLength = 12;

    /// <summary>HKDF-SHA256 without salt, 32 bytes.</summary>
    public static byte[] Hkdf(byte[] ikm, byte[] info) => HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, [], info);

    /// <summary>Opens ciphertext and tag; throws <see cref="CryptographicException"/> when it does not verify.</summary>
    public static byte[] Open(byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> sealedText, ReadOnlySpan<byte> aad)
    {
        var algorithm = AeadAlgorithm.ChaCha20Poly1305;
        if (key.Length != algorithm.KeySize || nonce.Length != algorithm.NonceSize || sealedText.Length < algorithm.TagSize)
        {
            throw new CryptographicException("Sealed data is malformed.");
        }

        using var imported = Key.Import(algorithm, key, KeyBlobFormat.RawSymmetricKey);
        return algorithm.Decrypt(imported, nonce, aad, sealedText) ?? throw new CryptographicException("Sealed data does not open.");
    }

    /// <summary>Seals plaintext; the result is ciphertext followed by the tag.</summary>
    public static byte[] Seal(byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
    {
        var algorithm = AeadAlgorithm.ChaCha20Poly1305;
        using var imported = Key.Import(algorithm, key, KeyBlobFormat.RawSymmetricKey);
        return algorithm.Encrypt(imported, nonce, aad, plaintext);
    }
}
