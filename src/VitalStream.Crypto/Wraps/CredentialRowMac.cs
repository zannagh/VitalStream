// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// The server's integrity tag over a stored API credential row:
/// <c>HMAC-SHA256(key = HKDF(ikm = pepper, salt = none, info = canon("VS1", "credential-row")), fields)</c>. The
/// pepper lives outside Postgres and its backups, so whoever can only write the database cannot make a row, or change
/// one, that the server will accept. The caller encodes the fields canonically.
/// </summary>
public static class CredentialRowMac
{
    public const int Size = 32;

    private const string Label = "credential-row";

    public static byte[] Compute(Pepper pepper, ReadOnlySpan<byte> fields)
    {
        var mac = new byte[Size];
        Compute(pepper, fields, mac);
        return mac;
    }

    /// <summary>Compares in constant time; false for a missing or short tag.</summary>
    public static bool Matches(Pepper pepper, ReadOnlySpan<byte> fields, ReadOnlySpan<byte> mac)
    {
        Span<byte> expected = stackalloc byte[Size];
        Compute(pepper, fields, expected);
        return mac.Length == Size && CryptographicOperations.FixedTimeEquals(expected, mac);
    }

    private static void Compute(Pepper pepper, ReadOnlySpan<byte> fields, Span<byte> mac)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        Span<byte> key = stackalloc byte[Size];
        try
        {
            pepper.CopyTo(pepperBytes);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, pepperBytes, key, [], new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).ToArray());
            HMACSHA256.HashData(key, fields, mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepperBytes);
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
