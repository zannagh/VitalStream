// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Http;

/// <summary>Checks the server's address, since the credential goes along with every request to it.</summary>
internal static class BaseAddress
{
    /// <summary>
    /// The root of /api/v1. Refused: anything but https (plain http only for a loopback address), a query, a fragment,
    /// or a user name or password in the address.
    /// </summary>
    public static string ApiRoot(Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri)
        {
            throw new ArgumentException("The server address is not an absolute URL.", nameof(baseAddress));
        }

        var secure = baseAddress.Scheme == Uri.UriSchemeHttps || (baseAddress.Scheme == Uri.UriSchemeHttp && baseAddress.IsLoopback);
        if (!secure)
        {
            throw new ArgumentException("The server address must use https (plain http only for localhost).", nameof(baseAddress));
        }

        if (baseAddress.OriginalString.AsSpan().IndexOfAny('?', '#') >= 0 || baseAddress.UserInfo.Length > 0)
        {
            throw new ArgumentException("The server address may not hold a query, a fragment, a user name or a password.", nameof(baseAddress));
        }

        return baseAddress.AbsoluteUri.TrimEnd('/') + "/api/v1/";
    }
}
