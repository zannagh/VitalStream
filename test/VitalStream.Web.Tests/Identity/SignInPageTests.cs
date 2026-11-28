// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.RegularExpressions;
using VitalStream.Web.Security;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The minimal sign-in page keeps to the content security policy.</summary>
public sealed partial class SignInPageTests
{
    [Fact]
    public async Task Page_IsServedUnderTheStrictPolicy_WithoutInlineScript()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var page = await client.GetAsync(new Uri("/", UriKind.Relative));
        var html = await page.Content.ReadAsStringAsync();
        using var script = await client.GetAsync(new Uri("/js/passkeys.js", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.All(ScriptTag().Matches(html), tag => Assert.Contains("src=\"/js/", tag.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(" on", OpeningTags(html), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("style", html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Script_NeverWritesServerTextAsHtml()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        var script = await client.GetStringAsync(new Uri("/js/passkeys.js", UriKind.Relative));

        Assert.DoesNotContain("innerHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("insertAdjacentHTML", script, StringComparison.Ordinal);
        Assert.DoesNotContain("eval(", script, StringComparison.Ordinal);
    }

    private static string OpeningTags(string html) => string.Join(' ', TagPattern().Matches(html).Select(m => m.Value));

    [GeneratedRegex("<script[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("<[a-z][^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex TagPattern();
}
