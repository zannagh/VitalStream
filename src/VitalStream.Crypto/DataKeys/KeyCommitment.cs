// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.DataKeys;

/// <summary>
/// Commitment tag of a data key: <c>commit_key = HKDF-SHA256(ikm = data key, salt = none, info = canon("VS1",
/// "commit"))</c>, <c>tag = HMAC-SHA256(commit_key, canon("VS1", "commit"))</c>. The data key itself is never used as
/// an HMAC key. ChaCha20-Poly1305 does not commit to its key; checking the tag pins each stored data key to exactly
/// one key value, and every sample's AAD carries the tag of the key that sealed it.
/// </summary>
internal static class KeyCommitment
{
    public const int TagSize = 32;

    private static readonly byte[] Label = new CanonicalWriter().Add(Vs1Suite.Name).Add(Vs1Suite.CommitmentLabel).ToArray();

    public static byte[] Compute(ReadOnlySpan<byte> key)
    {
        var tag = new byte[TagSize];
        Compute(key, tag);
        return tag;
    }

    /// <summary>Compares in constant time.</summary>
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> tag)
    {
        Span<byte> expected = stackalloc byte[TagSize];
        Compute(key, expected);
        return CryptographicOperations.FixedTimeEquals(expected, tag);
    }

    private static void Compute(ReadOnlySpan<byte> key, Span<byte> tag)
    {
        Span<byte> commitKey = stackalloc byte[TagSize];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, key, commitKey, [], Label);
            HMACSHA256.HashData(commitKey, Label, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(commitKey);
        }
    }
}
