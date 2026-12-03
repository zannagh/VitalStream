// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using VitalStream.Authentication.Credentials;

namespace VitalStream.Authentication.Webhooks;

/// <summary>A management key <c>vsm_&lt;id&gt;_&lt;secret&gt;</c>: the form of an API credential with a prefix of its own.</summary>
public static class ManagementToken
{
    public const string Prefix = "vsm_";

    public static string Format(Guid credentialId, ReadOnlySpan<byte> secret) =>
        Prefix + ApiCredentialToken.Format(credentialId, secret)[ApiCredentialToken.Prefix.Length..];

    /// <summary>Splits a presented key; false for anything else, API credentials included. The caller zeroes the secret.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Guid credentialId, [NotNullWhen(true)] out byte[]? secret)
    {
        credentialId = Guid.Empty;
        secret = null;
        return text is not null && text.StartsWith(Prefix, StringComparison.Ordinal)
            && ApiCredentialToken.TryParse(ApiCredentialToken.Prefix + text[Prefix.Length..], out credentialId, out secret);
    }
}
