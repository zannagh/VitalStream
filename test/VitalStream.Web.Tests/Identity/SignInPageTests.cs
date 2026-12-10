// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.RegularExpressions;
using VitalStream.Web.Security;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Identity;

/// <summary>The minimal sign-in page keeps to the content security policy.</summary>
public sealed class SignInPageTests
{
    [Fact]
    public async Task Page_IsServedUnderTheStrictPolicy_WithoutInlineScript()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var page = await client.GetAsync(new Uri("/signin", UriKind.Relative));
        var html = await page.Content.ReadAsStringAsync();
        using var script = await client.GetAsync(new Uri("/js/passkeys.js", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, page.Headers.GetValues("Content-Security-Policy").Single());
        MarkupAssert.NothingInline(html);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task InviteOnly_SaysSo_LinksTheSource_AndStartsWithTheButtonDisabled()
    {
        var html = await SignInAsync(publicSignUp: false);

        var text = string.Join(' ', Regex.Replace(html, "<[^>]+>", string.Empty).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(
            "This server is invite-only. Ask its owner for an invite code, or run your own VitalStream server: " +
            "github.com/zannagh/VitalStream.",
            text,
            StringComparison.Ordinal);
        Assert.Contains("href=\"https://github.com/zannagh/VitalStream\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"invite-code\"", html, StringComparison.Ordinal);
        var button = CreateButton(html);
        Assert.Contains(" disabled", button, StringComparison.Ordinal);
        Assert.Contains("data-needs=\"invite-code\"", button, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenSignUp_HasNoInviteOnlyMessage_AndAnEnabledButton()
    {
        var html = await SignInAsync(publicSignUp: true);

        Assert.DoesNotContain("invite-only", html, StringComparison.Ordinal);
        Assert.Contains("Invite code (optional)", html, StringComparison.Ordinal);
        var button = CreateButton(html);
        Assert.DoesNotContain("disabled", button, StringComparison.Ordinal);
        Assert.DoesNotContain("data-needs", button, StringComparison.Ordinal);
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

    private static async Task<string> SignInAsync(bool publicSignUp)
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:SignUp:PublicEnabled", publicSignUp ? "true" : "false"));
        using var client = factory.CreateClient();
        return await client.GetStringAsync(new Uri("/signin", UriKind.Relative));
    }

    private static string CreateButton(string html) => Regex.Match(html, "<button[^>]*id=\"signup\"[^>]*>").Value;
}
