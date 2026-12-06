// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace VitalStream.Client.Http;

/// <summary>Reads <c>&lt;prefix&gt;_&lt;32 hex&gt;_&lt;43 characters&gt;</c> without ever putting the text in an error.</summary>
internal static partial class BearerToken
{
    public static (Guid Id, string Token) Parse(string text, string prefix, string kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim();
        var match = Shape().Match(trimmed);
        if (!match.Success || !string.Equals(match.Groups[1].Value, prefix, StringComparison.Ordinal))
        {
            throw new FormatException($"Not {kind} ({prefix}_<32 hex>_<43 characters>).");
        }

        return (Guid.ParseExact(match.Groups[2].Value, "N"), trimmed);
    }

    [GeneratedRegex("^(vs|vsm|vsw)_([0-9a-f]{32})_[A-Za-z0-9_-]{43}$", RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
}
