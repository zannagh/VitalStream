// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// A webhook's signing key, <c>HKDF-SHA256(secret, info = canon("VS1", "webhook-sign", credential_id))</c>. The server
/// needs it for every delivery, also while the account is locked, so it is stored sealed (XChaCha20-Poly1305) under a
/// key derived from the instance pepper: a copy of the database alone signs nothing. The secret only proves who
/// sent a delivery: data is sealed to the receiver's public key, so whoever knows the secret opens nothing.
/// </summary>
public static class WebhookSigningKey
{
    public const int Size = 32;

    public const int MacSize = 32;

    private const string Label = "webhook-sign";

    private const string SealLabel = "webhook-seal";

    public static byte[] Derive(ReadOnlySpan<byte> secret, Guid credentialId)
    {
        var key = new byte[Size];
        KekDerivation.FromCredential(secret, credentialId, key, Label);
        return key;
    }

    /// <summary><c>HMAC-SHA256(key, ascii(delivery_id) "." ascii(timestamp) "." body)</c>.</summary>
    public static byte[] Sign(ReadOnlySpan<byte> key, string deliveryId, string timestamp, ReadOnlySpan<byte> body)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(System.Text.Encoding.ASCII.GetBytes(deliveryId + "." + timestamp + "."));
        mac.AppendData(body);
        return mac.GetHashAndReset();
    }

    /// <summary>Seals the key for storage as <c>nonce || ciphertext || tag</c>.</summary>
    public static byte[] Seal(Pepper pepper, Guid userId, Guid credentialId, ReadOnlySpan<byte> signingKey)
    {
        var kek = PepperSubkey.Derive(pepper, SealLabel);
        try
        {
            var wrapped = WrapAead.SealWithKek(kek, salt: null, Aad(userId, credentialId), signingKey, nonce: null);
            return [.. wrapped.Nonce, .. wrapped.Ciphertext];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Opens a stored key; the caller zeroes it.</summary>
    /// <exception cref="CryptographicException">The blob does not open under this pepper, account and credential.</exception>
    public static byte[] Open(Pepper pepper, Guid userId, Guid credentialId, byte[] sealedKey)
    {
        ArgumentNullException.ThrowIfNull(sealedKey);
        if (sealedKey.Length != WrapAead.NonceSize + Size + WrapAead.TagSize)
        {
            throw new CryptographicException(WrapAead.Failed);
        }

        var kek = PepperSubkey.Derive(pepper, SealLabel);
        var opened = new byte[Size];
        try
        {
            WrapAead.OpenWithKek(
                kek,
                Aad(userId, credentialId),
                new WrappedKey(null, sealedKey[..WrapAead.NonceSize], sealedKey[WrapAead.NonceSize..]),
                opened);
            return opened;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] Aad(Guid userId, Guid credentialId) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(SealLabel).Add(userId).Add(credentialId).ToArray();
}
