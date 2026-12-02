// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using VitalStream.Crypto.Devices;

namespace VitalStream.Authentication.Credentials;

/// <summary>Reads a pasted X25519 public key: 32 raw bytes as base64 or base64url. Keys every secret agrees with are refused.</summary>
public static class ClientPublicKey
{
    private const int MaxText = 64;

    public static bool TryParse(string? text, [NotNullWhen(true)] out byte[]? publicKey)
    {
        publicKey = null;
        if (text is null || text.Length > MaxText)
        {
            return false;
        }

        var bytes = new byte[DeviceKeys.PublicKeySize + 2];
        var standard = text.Trim().TrimEnd('=').Replace('-', '+').Replace('_', '/');
        standard = standard.PadRight((standard.Length + 3) / 4 * 4, '=');
        if (!Convert.TryFromBase64String(standard, bytes, out var written) || written != DeviceKeys.PublicKeySize
            || !DeviceKeys.IsAcceptable(bytes.AsSpan(0, written)))
        {
            return false;
        }

        publicKey = bytes[..written];
        return true;
    }
}
