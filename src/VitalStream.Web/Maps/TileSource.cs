// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace VitalStream.Web.Maps;

/// <summary>
/// A validated tile source: the address with its placeholders, and the one origin it names, which the content security
/// policy of the map's page allows for images.
/// </summary>
public sealed partial record TileSource(string Template, string Origin, string Host)
{
    public const string OpenStreetMapHost = "tile.openstreetmap.org";

    private static readonly string[] Placeholders = ["{z}", "{x}", "{y}"];

    public bool IsOpenStreetMap => Host == OpenStreetMapHost;

    /// <summary>
    /// False unless the address is https, names one plain host (no wildcard, subdomain pattern or user name) and holds
    /// <c>{z}</c>, <c>{x}</c> and <c>{y}</c> once each in its path, and no other braces.
    /// </summary>
    public static bool TryParse(string? template, out TileSource? source)
    {
        source = null;
        if (template is null || !Printable().IsMatch(template)
            || Placeholders.Any(p => Count(template, p) != 1 || Count(template.Split('?')[0], p) != 1))
        {
            return false;
        }

        var filled = Placeholders.Aggregate(template, (text, placeholder) => text.Replace(placeholder, "0", StringComparison.Ordinal));
        if (filled.AsSpan().IndexOfAny('{', '}') >= 0
            || !Uri.TryCreate(filled, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0
            || !HostName().IsMatch(uri.Host))
        {
            return false;
        }

        var origin = uri.IsDefaultPort ? "https://" + uri.Host : $"https://{uri.Host}:{uri.Port}";

        // The browser gets the text as written, so its host must read the same there as in the parsed address.
        if (!template.StartsWith(origin + "/", StringComparison.Ordinal))
        {
            return false;
        }

        source = new TileSource(template, origin, uri.Host);
        return true;
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    // Printable ASCII without space, quote, backslash or semicolon: nothing that could end a header value or a source.
    [GeneratedRegex("^[!#-:<-\\[\\]-~]{1,500}\\z")]
    private static partial Regex Printable();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)*\\z")]
    private static partial Regex HostName();
}
