// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace VitalStream.Authentication;

/// <summary>Random secrets handed to a browser or an operator, and the hashes under which they are stored.</summary>
public static class SecretTokens
{
    /// <summary>Longer input is not a token of ours, so it is refused before hashing.</summary>
    public const int MaxLength = 128;

    /// <summary>A new secret of <paramref name="bytes"/> random bytes, as unpadded base64url.</summary>
    public static string New(int bytes) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(bytes));

    /// <summary>SHA-256 of the token text. The tokens are 128 or 256 random bits, so no salt or slow hash is needed.</summary>
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    /// <summary>Whether <paramref name="token"/> could be one of ours at all; anything else is refused unhashed.</summary>
    public static bool IsPlausible([NotNullWhen(true)] string? token)
    {
        return !string.IsNullOrEmpty(token) && token.Length <= MaxLength && Base64Url.IsValid(token);
    }
}
