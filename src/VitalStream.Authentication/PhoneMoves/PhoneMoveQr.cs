// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The text of the move QR the web page shows (docs/phone-keys.md, vector <c>vs1/move-qr.json</c>): compact JSON with
/// exactly v, type, server, account, move and code, in that order; UUIDs in lowercase, the code in base64url without
/// padding.
/// </summary>
public static class PhoneMoveQr
{
    public const string Type = "vs-phone-move";

    public static string Text(string serverOrigin, Guid userId, Guid moveId, ReadOnlySpan<byte> code)
    {
        if (!IsOrigin(serverOrigin))
        {
            throw new ArgumentException("The server must be a bare https origin.", nameof(serverOrigin));
        }

        if (code.Length != PendingPhoneMoves.CodeSize)
        {
            throw new ArgumentException("The move code is 16 bytes.", nameof(code));
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("v", 1);
            writer.WriteString("type", Type);
            writer.WriteString("server", serverOrigin);
            writer.WriteString("account", userId.ToString("D"));
            writer.WriteString("move", moveId.ToString("D"));
            writer.WriteString("code", Base64Url.EncodeToString(code));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // Scheme, host and perhaps a port, written as the phone compares it: no path, query, fragment or user info.
    private static bool IsOrigin(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.GetLeftPart(UriPartial.Authority) == text && string.IsNullOrEmpty(uri.UserInfo);
}
