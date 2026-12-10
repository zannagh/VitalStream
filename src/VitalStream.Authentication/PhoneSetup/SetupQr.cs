// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// The text of the setup QR the web page shows (docs/phone-keys.md, vector <c>vs1/setup-qr.json</c>): compact JSON with
/// exactly v, type, server, account, code and qsk, in that order; the account in lowercase, the code in base64url without
/// padding, and qsk the fingerprint of the instance's queue-signing key in lowercase hex. No identity key fingerprint: the
/// account has none yet.
/// </summary>
public static class SetupQr
{
    public const string Type = "vs-setup";

    /// <summary>The length of a key fingerprint.</summary>
    public const int FingerprintBytes = 32;

    public static string Text(string serverOrigin, Guid userId, ReadOnlySpan<byte> code, ReadOnlySpan<byte> queueSigningFingerprint)
    {
        if (!IsOrigin(serverOrigin))
        {
            throw new ArgumentException("The server must be a bare https origin.", nameof(serverOrigin));
        }

        if (code.Length != PhoneSetupPolicy.CodeBytes)
        {
            throw new ArgumentException("The setup code is 16 bytes.", nameof(code));
        }

        if (queueSigningFingerprint.Length != FingerprintBytes)
        {
            throw new ArgumentException("The fingerprint is 32 bytes.", nameof(queueSigningFingerprint));
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("type", Type);
            writer.WriteString("server", serverOrigin);
            writer.WriteString("account", userId.ToString("D"));
            writer.WriteString("code", Base64Url.EncodeToString(code));
            writer.WriteString("qsk", Convert.ToHexStringLower(queueSigningFingerprint));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // Scheme, host and perhaps a port, written as the phone compares it: no path, query, fragment or user info.
    private static bool IsOrigin(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.GetLeftPart(UriPartial.Authority) == text && string.IsNullOrEmpty(uri.UserInfo);
}
