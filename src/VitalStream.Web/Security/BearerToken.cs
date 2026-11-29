// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Security;

/// <summary>
/// The token of a single <c>Authorization: Bearer</c> header; null for none, several, or another scheme. The scheme
/// name is matched ignoring case (RFC 7235); the token itself is compared exactly.
/// </summary>
public static class BearerToken
{
    private const string Scheme = "Bearer ";

    public static string? Read(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var values = request.Headers.Authorization;
        return values.Count == 1 && values[0] is { } value && value.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
            ? value[Scheme.Length..]
            : null;
    }
}
