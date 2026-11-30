// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// The stored form of a random token handed to a browser, a phone or the operator (session ids, pairing codes, invite
/// codes, the setup token): <c>HMAC-SHA256(key = HKDF(ikm = pepper, salt = none, info = canon("VS1", "token-hash")),
/// UTF-8 token text)</c>. The pepper lives outside Postgres and its backups, so someone who can only write the database
/// cannot store a row for a token they chose: they cannot compute its hash. Its own HKDF label keeps the key apart from
/// every other key derived from the pepper.
/// </summary>
public static class TokenHash
{
    public const int Size = 32;

    private const string Label = "token-hash";

    public static byte[] Compute(Pepper pepper, string token)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        ArgumentNullException.ThrowIfNull(token);
        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        Span<byte> key = stackalloc byte[Size];
        try
        {
            pepper.CopyTo(pepperBytes);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, pepperBytes, key, [], new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).ToArray());
            return HMACSHA256.HashData(key, System.Text.Encoding.UTF8.GetBytes(token));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepperBytes);
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
