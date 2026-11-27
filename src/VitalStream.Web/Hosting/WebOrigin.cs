// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;

namespace VitalStream.Web.Hosting;

/// <summary>Turns a configured URL into the exact text a browser sends in the <c>Origin</c> header.</summary>
public static class WebOrigin
{
    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? origin)
    {
        origin = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !IsBareOrigin(uri))
        {
            return false;
        }

        var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
        var port = uri.IsDefaultPort ? string.Empty : FormattableString.Invariant($":{uri.Port}");
        origin = $"{uri.Scheme}://{host.ToLowerInvariant()}{port}";
        return true;
    }

    private static bool IsBareOrigin(Uri uri)
    {
        return (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
               uri.UserInfo.Length == 0 &&
               uri.AbsolutePath == "/" &&
               uri.Query.Length == 0 &&
               uri.Fragment.Length == 0;
    }
}
