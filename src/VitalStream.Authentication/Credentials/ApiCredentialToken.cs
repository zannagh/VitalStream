// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The API credential <c>vs_&lt;id&gt;_&lt;secret&gt;</c>: the credential id as 32 lowercase hex digits and a 256-bit
/// secret as 43 characters of unpadded base64url. The server makes the secret, shows it once and keeps only what is
/// derived from it.
/// </summary>
public static class ApiCredentialToken
{
    public const string Prefix = "vs_";

    public const int SecretBytes = 32;

    private const int IdLength = 32;

    private static readonly int SecretLength = Base64Url.GetEncodedLength(SecretBytes);

    private static readonly int Length = Prefix.Length + IdLength + 1 + SecretLength;

    public static string Format(Guid credentialId, ReadOnlySpan<byte> secret) =>
        Prefix + credentialId.ToString("N") + "_" + Base64Url.EncodeToString(secret);

    /// <summary>Splits a presented credential into its id and secret; false for anything malformed. The caller zeroes the secret.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Guid credentialId, [NotNullWhen(true)] out byte[]? secret)
    {
        credentialId = Guid.Empty;
        secret = null;
        if (text is null || text.Length != Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || text[Prefix.Length + IdLength] != '_')
        {
            return false;
        }

        var id = text.AsSpan(Prefix.Length, IdLength);
        var encoded = text.AsSpan(Prefix.Length + IdLength + 1);
        var bytes = new byte[SecretBytes + 2];
        if (id.ContainsAnyExcept("0123456789abcdef") || !Guid.TryParseExact(id, "N", out credentialId)
            || !Base64Url.IsValid(encoded) || Base64Url.DecodeFromChars(encoded, bytes) != SecretBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            credentialId = Guid.Empty;
            return false;
        }

        secret = bytes[..SecretBytes];
        CryptographicOperations.ZeroMemory(bytes);
        return true;
    }
}
