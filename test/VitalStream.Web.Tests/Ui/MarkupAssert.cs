// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace VitalStream.Web.Tests.Ui;

/// <summary>What the content security policy refuses must not be in a page in the first place.</summary>
internal static partial class MarkupAssert
{
    /// <summary>
    /// A script is either one of the site's own files under /js/, or the browser reader's content-named module under /reader/,
    /// which every account's pages load and which must carry its integrity.
    /// </summary>
    private const string OwnScript = "^<script(?=[^>]*\\ssrc=\"/js/)|^<script(?=[^>]*\\ssrc=\"/reader/[^\"]+\\.js\")(?=[^>]*\\sintegrity=\"sha(?:256|384|512)-)";

    /// <summary>No inline script or style element, no style or event handler attribute, no script from elsewhere.</summary>
    public static void NothingInline(string html)
    {
        Assert.All(ScriptTag().Matches(html), tag => Assert.Matches(OwnScript, tag.Value));
        Assert.DoesNotMatch("<script[^>]*>\\s*[^\\s<]", html);
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        var tags = string.Join('\n', OpeningTag().Matches(html).Select(m => QuotedValue().Replace(m.Value, "\"\"")));
        Assert.DoesNotMatch("\\s(style|on[a-z]+)\\s*=", tags);
        Assert.DoesNotMatch("(?i)=\\s*[\"']?\\s*javascript:", html);
    }

    /// <summary>
    /// No base element, and every address in the page and every redirect starts at the root. The only ones elsewhere are
    /// the credits the map's tile policy asks for, the source repository the invite-only message points to, the app's
    /// App Store or TestFlight link the setup page shows, and the operator's privacy policy as the tests configure it.
    /// </summary>
    public static void AddressesFromRoot(string? location, string html)
    {
        Assert.True(location is null || location.StartsWith('/'), "Relative redirect: " + location);
        Assert.DoesNotContain("<base", html, StringComparison.OrdinalIgnoreCase);
        Assert.All(
            Address().Matches(html),
            address => Assert.Matches(
                "^(?:[/#]|(?:https://www\\.openstreetmap\\.org/(?:copyright|fixthemap)|https://github\\.com/zannagh/VitalStream)$|https://(?:apps|testflight)\\.apple\\.com/|https://example\\.org/privacy$)",
                address.Groups[1].Value));
    }

    [GeneratedRegex("<(?:a|form|link|script|img)\\b[^>]*?\\s(?:href|action|src)=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex("<script[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("<[a-zA-Z](?:\"[^\"]*\"|[^>\"])*>")]
    private static partial Regex OpeningTag();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex QuotedValue();
}
