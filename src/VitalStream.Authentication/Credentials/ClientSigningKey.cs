// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Writes;

namespace VitalStream.Authentication.Credentials;

/// <summary>A write client's Ed25519 public key as the API takes it: base64 of the 32 raw bytes, not of small order.</summary>
public static class ClientSigningKey
{
    public static bool TryParse(string? text, out byte[]? key)
    {
        key = null;
        if (string.IsNullOrEmpty(text) || text.Length > 64)
        {
            return false;
        }

        var bytes = new byte[32];
        if (!Convert.TryFromBase64String(text, bytes, out var written) || written != 32 || !ClientWriteSignature.IsAcceptableKey(bytes))
        {
            return false;
        }

        key = bytes;
        return true;
    }
}
