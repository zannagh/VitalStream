// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;

namespace VitalStream.Crypto.DataKeys;

/// <summary>
/// Commitment tag <c>HMAC-SHA256(key, "VS1/commit")</c>. ChaCha20-Poly1305 does not commit to its key; checking
/// the tag pins each stored data key to exactly one key value. It does not bind a sample ciphertext to its data key:
/// the sample AAD does not carry the tag, so a sender who makes two data keys could still craft one sample
/// ciphertext that opens under both.
/// </summary>
internal static class KeyCommitment
{
    public const int TagSize = 32;

    public static byte[] Compute(ReadOnlySpan<byte> key) =>
        HMACSHA256.HashData(key, System.Text.Encoding.ASCII.GetBytes(Vs1Suite.CommitmentMessage));

    /// <summary>Compares in constant time.</summary>
    public static bool Verify(ReadOnlySpan<byte> key, ReadOnlySpan<byte> tag)
    {
        Span<byte> expected = stackalloc byte[TagSize];
        HMACSHA256.HashData(key, System.Text.Encoding.ASCII.GetBytes(Vs1Suite.CommitmentMessage), expected);
        return CryptographicOperations.FixedTimeEquals(expected, tag);
    }
}
