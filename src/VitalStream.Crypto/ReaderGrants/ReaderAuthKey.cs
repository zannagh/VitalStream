// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>
/// The key a browser reader signs each sealed read with (docs/web-reading.md, vector vs1/reader-auth.json):
/// <c>HKDF-SHA256(secret, salt = empty, info = canon("VS1", "reader-auth", user_id, request_id), 32)</c>, where the browser
/// made the 32-byte secret, sent it once with its approval request, and keeps only a non-extractable HMAC key derived from it.
/// The MAC is <c>HMAC-SHA256(key, canon("VS1", "reader-request", method, path_and_query, grant_id, time_ms))</c>. The
/// server stores the key sealed under the instance pepper, so a copy of the database alone checks nothing.
/// </summary>
public static class ReaderAuthKey
{
    public const int SecretSize = 32;

    public const int Size = 32;

    public const int MacSize = 32;

    private const string SealLabel = "reader-auth-seal";

    public static byte[] Derive(ReadOnlySpan<byte> secret, Guid userId, Guid requestId)
    {
        if (secret.Length != SecretSize)
        {
            throw new ArgumentException("The secret has the wrong size.", nameof(secret));
        }

        var info = new CanonicalWriter().Add(Vs1Suite.Name).Add(Vs1Suite.ReaderAuthLabel).Add(userId).Add(requestId).ToArray();
        var key = new byte[Size];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, key, [], info);
        return key;
    }

    public static byte[] Message(string method, string pathAndQuery, Guid grantId, long timeMs) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(Vs1Suite.ReaderRequestLabel).Add(method).Add(pathAndQuery).Add(grantId).Add(timeMs).ToArray();

    public static byte[] Mac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message) => HMACSHA256.HashData(key, message);

    /// <summary>Whether <paramref name="mac"/> is the key's MAC over the message, compared in fixed time.</summary>
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, ReadOnlySpan<byte> mac)
    {
        Span<byte> expected = stackalloc byte[MacSize];
        HMACSHA256.HashData(key, message, expected);
        return mac.Length == MacSize && CryptographicOperations.FixedTimeEquals(expected, mac);
    }

    /// <summary>Seals the key for storage as <c>nonce || ciphertext || tag</c>, bound to the account and the request.</summary>
    public static byte[] Seal(Pepper pepper, Guid userId, Guid requestId, ReadOnlySpan<byte> key)
    {
        var kek = PepperSubkey.Derive(pepper, SealLabel);
        try
        {
            var wrapped = WrapAead.SealWithKek(kek, salt: null, Aad(userId, requestId), key, nonce: null);
            return [.. wrapped.Nonce, .. wrapped.Ciphertext];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <summary>Opens a stored key, or null when it does not open under this pepper, account and request; the caller zeroes it.</summary>
    public static byte[]? TryOpen(Pepper pepper, Guid userId, Guid requestId, byte[]? sealedKey)
    {
        if (sealedKey is not { Length: WrapAead.NonceSize + Size + WrapAead.TagSize })
        {
            return null;
        }

        var kek = PepperSubkey.Derive(pepper, SealLabel);
        var opened = new byte[Size];
        try
        {
            var wrapped = new WrappedKey(null, sealedKey[..WrapAead.NonceSize], sealedKey[WrapAead.NonceSize..]);
            return WrapAead.TryOpenWithKek(kek, Aad(userId, requestId), wrapped, opened) ? opened : null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] Aad(Guid userId, Guid requestId) =>
        new CanonicalWriter().Add(Vs1Suite.Name).Add(SealLabel).Add(userId).Add(requestId).ToArray();
}
