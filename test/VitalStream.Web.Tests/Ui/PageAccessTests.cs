// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using VitalStream.Core.Tests;
using VitalStream.Web.Security;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Who reaches which page, and what protects their forms.</summary>
public sealed class PageAccessTests
{
    private static readonly string[] Protected =
    [
        "/", "/setup", "/setup/confirm", "/unlock", "/data", "/devices", "/sessions",
        "/security", "/security/keys", "/security/keys/confirm", "/security/recover", "/security/reset", "/security/delete",
        "/security/export", "/security/move", "/security/freeze", "/security/passkeys", "/security/new-iphone",
    ];

    public static TheoryData<string> ProtectedPages() => new(Protected);

    [Fact]
    public void OnlyTheSignInPage_IsPublic()
    {
        var pages = typeof(PageAccessMiddleware).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes<RouteAttribute>().Any())
            .ToList();

        Assert.NotEmpty(pages);
        var open = pages.Where(t => t.IsDefined(typeof(PublicPageAttribute))).Select(t => t.GetCustomAttribute<RouteAttribute>()!.Template);
        Assert.Equal([PageAccessMiddleware.SignInPath], open);
    }

    [Theory]
    [MemberData(nameof(ProtectedPages))]
    public async Task WithoutSession_APageRedirectsToSignIn(string path)
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri(TestHost.PublicOrigin) });
        using var browser = new Browser(client);

        var read = await browser.OpenAsync(path);
        using var posted = await browser.PostFormAsync(path, [KeyValuePair.Create("_handler", "sign-out")]);

        Assert.Equal(PageAccessMiddleware.SignInPath, read.Location);
        Assert.Empty(read.Html);
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
    }

    [PostgresFact]
    public async Task EveryPage_KeepsTheStrictPolicy_AndHasNothingInline()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        foreach (var path in Protected)
        {
            using var response = await browser.GetAsync(path);
            var html = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            MarkupAssert.NothingInline(html);
        }
    }

    [PostgresFact]
    public async Task AForm_NeedsItsAntiforgeryToken_AndTheOwnOrigin()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));
        var page = await browser.OpenAsync("/sessions");
        KeyValuePair<string, string>[] fields = [KeyValuePair.Create("_handler", "sign-out")];
        KeyValuePair<string, string>[] withToken = [.. fields, KeyValuePair.Create(PageForms.TokenField, PageForms.Token(page.Html))];

        using var withoutToken = await browser.PostFormAsync("/sessions", fields);
        browser.Origin = "https://evil.vitalstream.test";
        using var foreign = await browser.PostFormAsync("/sessions", withToken);
        browser.Origin = null;
        using var noOrigin = await browser.PostFormAsync("/sessions", withToken);

        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noOrigin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/sessions")).StatusCode);
        var cookie = browser.LastSetCookieFor("__Host-vs_antiforgery")!;
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }
}
