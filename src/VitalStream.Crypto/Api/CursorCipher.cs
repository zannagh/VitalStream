// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using NSec.Cryptography;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Crypto.Api;

/// <summary>
/// Seals an API paging position (two 64-bit numbers) into opaque text. XChaCha20-Poly1305 under
/// <c>HKDF-SHA256(pepper, info = canon("VS1","api-cursor"))</c> with a random nonce, so the position is hidden (the
/// change feed's numbers come from one sequence for all accounts and would show how much others write) and cannot be
/// changed or made up. The caller's <c>scope</c> (who asks, and for which query) is bound as associated data, so a
/// cursor works only for the query and credential it was issued to. Replacing the pepper invalidates every cursor.
/// </summary>
public static class CursorCipher
{
    /// <summary>Longer text is refused before it is decoded.</summary>
    public const int MaxTextLength = 128;

    private const string Label = "api-cursor";

    private const byte Version = 1;

    private const int PositionSize = 1 + (2 * sizeof(long));

    private static readonly AeadAlgorithm Aead = AeadAlgorithm.XChaCha20Poly1305;

    public static string Seal(Pepper pepper, ReadOnlySpan<byte> scope, long first, long second)
    {
        Span<byte> position = stackalloc byte[PositionSize];
        position[0] = Version;
        BinaryPrimitives.WriteInt64BigEndian(position[1..], first);
        BinaryPrimitives.WriteInt64BigEndian(position[(1 + sizeof(long))..], second);
        var nonce = RandomNumberGenerator.GetBytes(Aead.NonceSize);
        using var key = DeriveKey(pepper);
        return Base64Url.EncodeToString([.. nonce, .. Aead.Encrypt(key, nonce, scope, position)]);
    }

    /// <summary>False for text that was not sealed by <see cref="Seal"/> for this pepper and <paramref name="scope"/>.</summary>
    public static bool TryOpen(Pepper pepper, ReadOnlySpan<byte> scope, string? text, out long first, out long second)
    {
        (first, second) = (0, 0);
        if (text is null || text.Length > MaxTextLength || !Base64Url.IsValid(text))
        {
            return false;
        }

        var bytes = Base64Url.DecodeFromChars(text);
        if (bytes.Length != Aead.NonceSize + PositionSize + Aead.TagSize)
        {
            return false;
        }

        Span<byte> position = stackalloc byte[PositionSize];
        using var key = DeriveKey(pepper);
        if (!Aead.Decrypt(key, bytes.AsSpan(0, Aead.NonceSize), scope, bytes.AsSpan(Aead.NonceSize), position) || position[0] != Version)
        {
            return false;
        }

        first = BinaryPrimitives.ReadInt64BigEndian(position[1..]);
        second = BinaryPrimitives.ReadInt64BigEndian(position[(1 + sizeof(long))..]);
        return true;
    }

    private static Key DeriveKey(Pepper pepper)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        Span<byte> pepperBytes = stackalloc byte[Pepper.Size];
        Span<byte> key = stackalloc byte[Aead.KeySize];
        try
        {
            pepper.CopyTo(pepperBytes);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, pepperBytes, key, [], new CanonicalWriter().Add(Vs1Suite.Name).Add(Label).ToArray());
            return Key.Import(Aead, key, KeyBlobFormat.RawSymmetricKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepperBytes);
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
