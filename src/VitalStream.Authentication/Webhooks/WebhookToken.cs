// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// A webhook's secret as shown once: <c>vsw_&lt;credential id as 32 hex digits&gt;_&lt;43 characters of unpadded
/// base64url&gt;</c>. The server never reads it back; the receiver derives the signing key and the key that opens the
/// hook's wraps from it.
/// </summary>
public static class WebhookToken
{
    public const string Prefix = "vsw_";

    public const int SecretBytes = 32;

    public static string Format(Guid credentialId, ReadOnlySpan<byte> secret) =>
        Prefix + credentialId.ToString("N") + "_" + Base64Url.EncodeToString(secret);
}
