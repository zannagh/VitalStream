// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Wraps;

/// <summary>
/// A 256-bit key for one purpose, derived from the instance pepper:
/// <c>HKDF-SHA256(ikm = pepper, salt = none, info = canon("VS1", label))</c>. Each label gives an independent key, so
/// a key for files kept outside the database (like a key ring) never equals one used anywhere else.
/// </summary>
public static class PepperSubkey
{
    public const int Size = 32;

    /// <summary>Derives the key for <paramref name="label"/>; the caller zeroes it after use.</summary>
    public static byte[] Derive(Pepper pepper, string label)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        ArgumentException.ThrowIfNullOrEmpty(label);
        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        var key = new byte[Size];
        try
        {
            pepper.CopyTo(pepperBytes);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, pepperBytes, key, [], new CanonicalWriter().Add(Vs1Suite.Name).Add(label).ToArray());
            return key;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepperBytes);
        }
    }
}
