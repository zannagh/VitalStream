// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The phone's key seals: private keys under the root key, and the root key under the recovery code. The server stores
/// them and cannot open them; this exists only so the tests can check that both languages agree on the bytes.
/// </summary>
internal static class PhoneKeySeal
{
    public const int SaltSize = 32;

    public const int SecretSize = 32;

    public const int SealedSize = SaltSize + SecretSize + TagSize;

    public const string IdentityTarget = "identity";

    private const int TagSize = 16;

    private const string Failed = "The key seal could not be opened.";

    private static readonly AeadAlgorithm Algorithm = AeadAlgorithm.ChaCha20Poly1305;

    /// <summary>Describes a private key under the root key; target is <see cref="IdentityTarget"/> (group epoch 0) or a group name.</summary>
    public static byte[] KeyContext(Guid userId, long keyEpoch, string target, long groupEpoch, byte[] publicKey)
    {
        var valid = target == IdentityTarget ? groupEpoch == 0 : Vs1TypeGroups.Groups.Contains(target) && groupEpoch >= 1;
        if (!valid || keyEpoch < 1 || publicKey.Length != SecretSize)
        {
            throw new ArgumentException("Not a key slot.", nameof(target));
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name).Add(Vs1Suite.KeySealLabel).Add(PhoneManifest.Version)
            .Add(userId).Add(keyEpoch).AddAscii(target).Add(groupEpoch).Add(publicKey)
            .ToArray();
    }

    public static byte[] RecoveryContext(Guid userId, Guid recoveryId, long keyEpoch, byte[] identityPublicKey)
    {
        if (keyEpoch < 1 || identityPublicKey.Length != SecretSize)
        {
            throw new ArgumentException("Not a recovery slot.", nameof(keyEpoch));
        }

        return new CanonicalWriter()
            .Add(Vs1Suite.Name).Add(Vs1Suite.RecoverySealLabel).Add(PhoneManifest.Version)
            .Add(userId).Add(recoveryId).Add(keyEpoch).Add(identityPublicKey)
            .ToArray();
    }

    /// <summary>Seals <paramref name="secret"/>; a null <paramref name="salt"/> draws a random one. Test vectors pass their own.</summary>
    public static byte[] Seal(ReadOnlySpan<byte> sealingSecret, byte[] context, ReadOnlySpan<byte> secret, byte[]? salt = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(SaltSize);
        if (secret.Length != SecretSize || salt.Length != SaltSize)
        {
            throw new ArgumentException("A sealed secret and its salt are 32 bytes each.", nameof(secret));
        }

        using var key = DeriveKey(sealingSecret, salt, context);
        return [.. salt, .. Algorithm.Encrypt(key, new byte[Algorithm.NonceSize], context, secret)];
    }

    /// <exception cref="CryptographicException">The seal does not open for this context.</exception>
    public static byte[] Open(ReadOnlySpan<byte> sealingSecret, byte[] context, byte[] sealedSecret)
    {
        if (sealedSecret.Length != SealedSize)
        {
            throw new CryptographicException(Failed);
        }

        using var key = DeriveKey(sealingSecret, sealedSecret[..SaltSize], context);
        return Algorithm.Decrypt(key, new byte[Algorithm.NonceSize], context, sealedSecret.AsSpan(SaltSize))
            ?? throw new CryptographicException(Failed);
    }

    /// <summary>Opens a private key and checks that it belongs to the public key its context names.</summary>
    /// <exception cref="CryptographicException">The seal does not open, or holds another key.</exception>
    public static byte[] OpenPrivateKey(ReadOnlySpan<byte> rootKey, byte[] context, string target, byte[] publicKey, byte[] sealedKey)
    {
        var raw = Open(rootKey, context, sealedKey);
        Algorithm algorithm = target == IdentityTarget ? SigningKeys.Algorithm : KeyAgreementAlgorithm.X25519;
        using var key = Key.Import(algorithm, raw, KeyBlobFormat.RawPrivateKey);
        if (key.PublicKey.Export(KeyBlobFormat.RawPublicKey).AsSpan().SequenceEqual(publicKey))
        {
            return raw;
        }

        CryptographicOperations.ZeroMemory(raw);
        throw new CryptographicException(Failed);
    }

    /// <summary>A fresh salt gives every seal its own key, so the fixed nonce is used once per key.</summary>
    private static Key DeriveKey(ReadOnlySpan<byte> sealingSecret, byte[] salt, byte[] context)
    {
        if (sealingSecret.Length is not (SecretSize or Wraps.RecoveryCode.Size))
        {
            throw new ArgumentException("Not a root key or recovery code.", nameof(sealingSecret));
        }

        Span<byte> raw = stackalloc byte[SecretSize];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sealingSecret, raw, salt, context);
            return Key.Import(Algorithm, raw, KeyBlobFormat.RawSymmetricKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }
}
