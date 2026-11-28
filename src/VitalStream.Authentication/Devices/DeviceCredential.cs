// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// The device credential <c>vsd_&lt;id&gt;_&lt;secret&gt;</c>: the device id as 32 lowercase hex digits and a 256-bit
/// secret as 43 characters of unpadded base64url. The phone makes every secret itself and sends only its hash,
/// <c>SHA-256</c> of the 32 secret bytes, when it proposes it; the server stores only hashes.
/// </summary>
public static class DeviceCredential
{
    public const string Prefix = "vsd_";

    public const int SecretBytes = 32;

    public const int HashSize = 32;

    private const int IdLength = 32;

    private static readonly int SecretLength = Base64Url.GetEncodedLength(SecretBytes);

    private static readonly int Length = Prefix.Length + IdLength + 1 + SecretLength;

    public static string Format(Guid deviceId, ReadOnlySpan<byte> secret) =>
        Prefix + deviceId.ToString("N") + "_" + Base64Url.EncodeToString(secret);

    /// <summary>The stored hash of a secret.</summary>
    public static byte[] Hash(ReadOnlySpan<byte> secret) => SHA256.HashData(secret);

    /// <summary>Splits a presented credential into the device id and the hash of its secret; false for anything malformed.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Guid deviceId, [NotNullWhen(true)] out byte[]? secretHash)
    {
        deviceId = Guid.Empty;
        secretHash = null;
        if (text is null || text.Length != Length || !text.StartsWith(Prefix, StringComparison.Ordinal)
            || text[Prefix.Length + IdLength] != '_')
        {
            return false;
        }

        var id = text.AsSpan(Prefix.Length, IdLength);
        var secret = text.AsSpan(Prefix.Length + IdLength + 1);
        Span<byte> bytes = stackalloc byte[SecretBytes + 2];
        try
        {
            if (id.ContainsAnyExcept("0123456789abcdef") || !Guid.TryParseExact(id, "N", out deviceId)
                || !Base64Url.IsValid(secret) || Base64Url.DecodeFromChars(secret, bytes) != SecretBytes)
            {
                deviceId = Guid.Empty;
                return false;
            }

            secretHash = Hash(bytes[..SecretBytes]);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Constant-time comparison of two hashes; false when either is missing.</summary>
    public static bool Matches(byte[] presented, byte[]? stored) =>
        stored is not null && CryptographicOperations.FixedTimeEquals(presented, stored);
}
