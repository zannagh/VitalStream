// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// The stored form of a random token handed to a browser, a phone or the operator (session ids, setup and recovery codes, invite
/// codes, the setup token): <c>HMAC-SHA256(key = HKDF(ikm = pepper, salt = none, info = canon("VS1", "token-hash")),
/// canon(purpose, token text))</c>, with purpose <c>session</c> or <c>code</c>, so a hash of one kind never matches the
/// other. The pepper lives outside Postgres and its backups, so someone who can only write the database
/// cannot store a row for a token they chose: they cannot compute its hash. Its own HKDF label keeps the key apart from
/// every other key derived from the pepper.
/// </summary>
public static class TokenHash
{
    public const int Size = 32;

    /// <summary>Session ids and one-time codes are hashed under different purpose labels.</summary>
    public const string SessionPurpose = "session";

    public const string CodePurpose = "code";

    private const string Label = "token-hash";

    public static byte[] Compute(Pepper pepper, string purpose, string token)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        ArgumentNullException.ThrowIfNull(token);
        if (purpose is not (SessionPurpose or CodePurpose))
        {
            throw new ArgumentException("Unknown token purpose.", nameof(purpose));
        }

        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        Span<byte> key = stackalloc byte[Size];
        try
        {
            pepper.CopyTo(pepperBytes);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, pepperBytes, key, [], new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).ToArray());
            return HMACSHA256.HashData(key, new CanonicalWriter().Add(purpose).Add(token).ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepperBytes);
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
