// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;

namespace VitalStream.Web.Tests.Ui;

/// <summary>What the content security policy refuses must not be in a page in the first place.</summary>
internal static partial class MarkupAssert
{
    /// <summary>No inline script or style element, no style or event handler attribute, no script from elsewhere.</summary>
    public static void NothingInline(string html)
    {
        Assert.All(ScriptTag().Matches(html), tag => Assert.Contains("src=\"/js/", tag.Value, StringComparison.Ordinal));
        Assert.DoesNotContain("<style", html, StringComparison.OrdinalIgnoreCase);
        var tags = string.Join('\n', OpeningTag().Matches(html).Select(m => QuotedValue().Replace(m.Value, "\"\"")));
        Assert.DoesNotMatch("\\s(style|on[a-z]+)\\s*=", tags);
        Assert.DoesNotContain("javascript:", html, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("<script[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("<[a-zA-Z](?:\"[^\"]*\"|[^>\"])*>")]
    private static partial Regex OpeningTag();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex QuotedValue();
}
