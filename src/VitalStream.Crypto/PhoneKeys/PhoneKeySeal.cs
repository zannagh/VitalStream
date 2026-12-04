// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The phone's key seals: private keys under the root key, and the root key under the recovery code. The server stores
/// them and cannot open them; this exists only so the tests can check that both languages agree on the bytes.
/// </summary>
internal static class PhoneKeySeal
{
    public const int SaltSize = 32;

    public const int ContentSize = 32;

    public const int SealedSize = SaltSize + ContentSize + TagSize;

    private const int TagSize = 16;

    private const string Failed = "The key seal could not be made or opened.";

    private static readonly AeadAlgorithm Algorithm = AeadAlgorithm.ChaCha20Poly1305;

    /// <summary>Seals <paramref name="content"/>; a null <paramref name="salt"/> draws a random one. Test vectors pass their own.</summary>
    /// <exception cref="CryptographicException">The content or the secret does not belong to the slot.</exception>
    public static byte[] Seal(ReadOnlySpan<byte> secret, KeySealContext context, ReadOnlySpan<byte> content, byte[]? salt = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(SaltSize);
        if (salt.Length != SaltSize || !context.Fits(content))
        {
            throw new CryptographicException(Failed);
        }

        using var key = DeriveKey(secret, salt, context);
        return [.. salt, .. Algorithm.Encrypt(key, new byte[Algorithm.NonceSize], context.Encoded, content)];
    }

    /// <exception cref="CryptographicException">The seal does not open in this slot, or holds another key.</exception>
    public static byte[] Open(ReadOnlySpan<byte> secret, KeySealContext context, byte[] sealedKey)
    {
        if (sealedKey.Length != SealedSize)
        {
            throw new CryptographicException(Failed);
        }

        using var key = DeriveKey(secret, sealedKey[..SaltSize], context);
        var content = Algorithm.Decrypt(key, new byte[Algorithm.NonceSize], context.Encoded, sealedKey.AsSpan(SaltSize))
            ?? throw new CryptographicException(Failed);
        if (context.Fits(content))
        {
            return content;
        }

        CryptographicOperations.ZeroMemory(content);
        throw new CryptographicException(Failed);
    }

    /// <summary>A fresh salt gives every seal its own key, so the fixed nonce is used once per key.</summary>
    private static Key DeriveKey(ReadOnlySpan<byte> secret, byte[] salt, KeySealContext context)
    {
        if (secret.Length != context.SecretSize)
        {
            throw new CryptographicException(Failed);
        }

        Span<byte> raw = stackalloc byte[ContentSize];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, raw, salt, context.Encoded);
            return Key.Import(Algorithm, raw, KeyBlobFormat.RawSymmetricKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
