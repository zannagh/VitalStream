// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// The form of a target address: absolute <c>https</c>, no user name or password, no fragment. Where the host name leads
/// is checked when a delivery is sent, since that can change at any time.
/// </summary>
public static class WebhookUrl
{
    public static bool TryNormalize(string? text, [NotNullWhen(true)] out string? url)
    {
        url = null;
        if (text is null || text.Length > WebhookPolicy.MaxUrlLength || text.Any(char.IsControl)
            || !Uri.TryCreate(text.Trim(), UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps || parsed.UserInfo.Length > 0 || parsed.Fragment.Length > 0 || parsed.Host.Length == 0
            || parsed.AbsoluteUri.Length > WebhookPolicy.MaxUrlLength)
        {
            return false;
        }

        url = parsed.AbsoluteUri;
        return true;
    }
}
