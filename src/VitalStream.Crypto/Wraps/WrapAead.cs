// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.Wraps;

/// <summary>XChaCha20-Poly1305 with a random 192-bit nonce, the AEAD of every VS1 key wrap.</summary>
internal static class WrapAead
{
    public const int KeySize = 32;

    public const int NonceSize = 24;

    public const int TagSize = 16;

    public const string Failed = "The key could not be unwrapped.";

    public static readonly AeadAlgorithm Algorithm = AeadAlgorithm.XChaCha20Poly1305;

    /// <summary>Seals under <paramref name="key"/>; a null <paramref name="nonce"/> draws a random one. Test vectors pass their own.</summary>
    public static (byte[] Nonce, byte[] Ciphertext) Seal(Key key, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext, byte[]? nonce)
    {
        nonce ??= RandomNumberGenerator.GetBytes(NonceSize);
        return (nonce, Algorithm.Encrypt(key, nonce, aad, plaintext));
    }

    /// <summary>Opens into <paramref name="plaintext"/>, which must be exactly the ciphertext length minus the tag.</summary>
    /// <exception cref="CryptographicException">The input is malformed or fails authentication.</exception>
    public static void Open(Key key, ReadOnlySpan<byte> aad, byte[] nonce, byte[] ciphertext, Span<byte> plaintext)
    {
        ArgumentNullException.ThrowIfNull(nonce);
        ArgumentNullException.ThrowIfNull(ciphertext);
        if (nonce.Length != NonceSize
            || ciphertext.Length != plaintext.Length + TagSize
            || !Algorithm.Decrypt(key, nonce, aad, ciphertext, plaintext))
        {
            throw new CryptographicException(Failed);
        }
    }

    /// <summary>Seals under raw key-encryption key bytes; the caller zeroes them.</summary>
    public static WrappedKey SealWithKek(ReadOnlySpan<byte> kek, byte[]? salt, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> plaintext, byte[]? nonce)
    {
        using var key = Key.Import(Algorithm, kek, KeyBlobFormat.RawSymmetricKey);
        var (usedNonce, ciphertext) = Seal(key, aad, plaintext, nonce);
        return new WrappedKey(salt, usedNonce, ciphertext);
    }

    /// <summary>
    /// Opens under raw key-encryption key bytes; false only when authentication fails (a wrong key). The caller zeroes
    /// the key and <paramref name="plaintext"/>.
    /// </summary>
    /// <exception cref="CryptographicException">The input is malformed.</exception>
    public static bool TryOpenWithKek(ReadOnlySpan<byte> kek, ReadOnlySpan<byte> aad, WrappedKey wrapped, Span<byte> plaintext)
    {
        ArgumentNullException.ThrowIfNull(wrapped);
        if (wrapped.Nonce is not { Length: NonceSize } || wrapped.Ciphertext?.Length != plaintext.Length + TagSize)
        {
            throw new CryptographicException(Failed);
        }

        using var key = Key.Import(Algorithm, kek, KeyBlobFormat.RawSymmetricKey);
        return Algorithm.Decrypt(key, wrapped.Nonce, aad, wrapped.Ciphertext, plaintext);
    }

    /// <summary>Opens under raw key-encryption key bytes; the caller zeroes them and <paramref name="plaintext"/>.</summary>
    /// <exception cref="CryptographicException">The input is malformed or fails authentication.</exception>
    public static void OpenWithKek(ReadOnlySpan<byte> kek, ReadOnlySpan<byte> aad, WrappedKey wrapped, Span<byte> plaintext)
    {
        ArgumentNullException.ThrowIfNull(wrapped);
        using var key = Key.Import(Algorithm, kek, KeyBlobFormat.RawSymmetricKey);
        Open(key, aad, wrapped.Nonce, wrapped.Ciphertext, plaintext);
    }
}
