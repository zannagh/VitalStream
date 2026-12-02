// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Hpke;
using VitalStream.Crypto.Keys;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// Seals an access key to the owner without the root key: HPKE to an X25519 key pair whose private half is
/// <c>HKDF-SHA256(root key, info = canon("VS1", "hook-escrow", user_id, key_epoch))</c>. A management key carries the
/// public half, so a webhook it makes can still get rotated group keys from an unlocked session. Sealing proves nothing
/// about who sealed: the caller checks a hash of the blob that the server tagged.
/// </summary>
public static class AccessKeyEscrow
{
    /// <summary>The size of a sealed access key; differs from one sealed under the root key.</summary>
    public const int SealedSize = Vs1Hpke.EncapsulatedKeySize + CredentialAccessKey.Size + Vs1Hpke.TagSize;

    private const string Label = "hook-escrow";

    /// <summary>The public half for the account and key epoch.</summary>
    public static byte[] PublicKey(RootKey rootKey, Guid userId, long keyEpoch)
    {
        using var key = PrivateKey(rootKey, userId, keyEpoch);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }

    /// <summary>Seals <paramref name="accessKey"/>; stored as <c>enc || ciphertext</c>.</summary>
    /// <exception cref="CryptographicException">The public key is malformed.</exception>
    internal static byte[] Seal(byte[] publicKey, RootSealSlot slot, ReadOnlySpan<byte> accessKey)
    {
        if (!NSec.Cryptography.PublicKey.TryImport(KeyAgreementAlgorithm.X25519, publicKey, KeyBlobFormat.RawPublicKey, out var recipient))
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        var sealedBox = Vs1Hpke.Seal(recipient!, Info(slot), [], accessKey);
        return [.. sealedBox.EncapsulatedKey, .. sealedBox.Ciphertext];
    }

    /// <summary>Opens into <paramref name="accessKey"/>; the caller zeroes it.</summary>
    /// <exception cref="CryptographicException">The blob does not open under this root key and slot.</exception>
    internal static void Open(RootKey rootKey, RootSealSlot slot, byte[] sealedKey, Span<byte> accessKey)
    {
        using var key = PrivateKey(rootKey, slot.UserId, slot.KeyEpoch);
        var split = Vs1Hpke.EncapsulatedKeySize;
        Vs1Hpke.Open(key, sealedKey.AsSpan(0, split), Info(slot), [], sealedKey.AsSpan(split), accessKey);
    }

    private static byte[] Info(RootSealSlot slot) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).Add(slot.ToAad()).ToArray();

    private static Key PrivateKey(RootKey rootKey, Guid userId, long keyEpoch)
    {
        ArgumentNullException.ThrowIfNull(rootKey);
        Span<byte> root = stackalloc byte[RootKey.Size];
        Span<byte> seed = stackalloc byte[CredentialAccessKey.Size];
        try
        {
            rootKey.Export(root);
            var info = new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).Add(userId).Add(keyEpoch).ToArray();
            HKDF.DeriveKey(HashAlgorithmName.SHA256, root, seed, [], info);
            return Key.Import(KeyAgreementAlgorithm.X25519, seed, KeyBlobFormat.RawPrivateKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(root);
            CryptographicOperations.ZeroMemory(seed);
        }
    }
}
