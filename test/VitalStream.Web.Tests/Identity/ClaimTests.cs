// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class ClaimTests
{
    [PostgresFact]
    public async Task Claim_CreatesTheOwnerAndSignsIn()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();
        using var authenticator = new SoftwareAuthenticator();

        using var claimed = await PasskeyFlows.ClaimAsync(browser, authenticator, await host.SetupTokenAsync());

        Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
        var cookie = browser.LastSetCookie!.ToLowerInvariant();
        Assert.Contains("secure", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.Ordinal);
        Assert.Contains("samesite=lax", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("domain=", cookie, StringComparison.Ordinal);

        Assert.False(File.Exists(host.TokenFile));
        Assert.Null(browser.Cookie(CeremonyCookie.Name));

        using var me = await browser.GetAsync("/auth/me");
        var account = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Synthetic Owner", account.GetProperty("name").GetString());
        Assert.True(account.GetProperty("isOwner").GetBoolean());
    }

    [PostgresFact]
    public async Task SetupToken_IsSingleUse()
    {
        await using var host = IdentityHost.Start();
        var token = await host.SetupTokenAsync();
        using var first = host.NewBrowser();
        using var second = host.NewBrowser();
        using var authenticator = new SoftwareAuthenticator();
        (await PasskeyFlows.ClaimAsync(first, authenticator, token)).EnsureSuccessStatusCode();

        using var again = await second.PostAsync("/auth/claim", new { setupToken = token, name = "Intruder" });

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [PostgresFact]
    public async Task TwoCeremoniesOnOneToken_OnlyTheFirstToFinishCreatesAnAccount()
    {
        await using var host = IdentityHost.Start();
        var token = await host.SetupTokenAsync();
        using var first = host.NewBrowser();
        using var second = host.NewBrowser();
        using var firstKey = new SoftwareAuthenticator();
        using var secondKey = new SoftwareAuthenticator();
        var firstStart = await PasskeyFlows.StartClaimAsync(first, token);
        var secondStart = await PasskeyFlows.StartClaimAsync(second, token);

        using var won = await PasskeyFlows.FinishRegistrationAsync(first, firstKey, firstStart);
        using var lost = await PasskeyFlows.FinishRegistrationAsync(second, secondKey, secondStart);

        Assert.Equal(HttpStatusCode.OK, won.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, lost.StatusCode);
        Assert.Null(second.Session);
        await using var context = host.Contexts.For(null);
        Assert.Equal(1, await context.Users.IgnoreQueryFilters().CountAsync());
    }

    [PostgresFact]
    public async Task ExpiredSetupToken_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var token = await host.SetupTokenAsync();
        host.Clock.Advance(SetupTokens.Lifetime + TimeSpan.FromSeconds(1));
        using var browser = host.NewBrowser();

        using var response = await browser.PostAsync("/auth/claim", new { setupToken = token, name = "Late" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task UnknownOrMalformedTokensAndNames_AreRefused()
    {
        await using var host = IdentityHost.Start();
        var token = await host.SetupTokenAsync();
        using var browser = host.NewBrowser();
        object[] bodies =
        [
            new { setupToken = SecretTokens.New(32), name = "Guess" },
            new { setupToken = "not base64url!", name = "Guess" },
            new { setupToken = new string('a', 500), name = "Guess" },
            new { setupToken = token, name = string.Empty },
            new { setupToken = token, name = "line\nbreak" },
            new { setupToken = token, name = new string('n', 65) },
        ];

        foreach (var body in bodies)
        {
            using var response = await browser.PostAsync("/auth/claim", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [PostgresFact]
    public async Task RegistrationCeremony_CannotBeReplayed()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();
        using var authenticator = new SoftwareAuthenticator();
        var started = await PasskeyFlows.StartClaimAsync(browser, await host.SetupTokenAsync());
        var body = PasskeyFlows.Finish(started, authenticator.Create(started.GetProperty("options")));
        (await browser.PostAsync("/auth/register", body)).EnsureSuccessStatusCode();

        using var replayed = await host.NewBrowser().PostAsync("/auth/register", body);

        Assert.Equal(HttpStatusCode.BadRequest, replayed.StatusCode);
    }

    [PostgresTheory]
    [InlineData("no user verification")]
    [InlineData("foreign origin")]
    [InlineData("sibling origin")]
    [InlineData("foreign RP id")]
    public async Task Registration_ThatBreaksAWebAuthnRule_IsRefusedAndKeepsTheToken(string broken)
    {
        await using var host = IdentityHost.Start();
        var token = await host.SetupTokenAsync();
        using var browser = host.NewBrowser();
        using var bad = new SoftwareAuthenticator();
        Break(bad, broken);

        using var refused = await PasskeyFlows.ClaimAsync(browser, bad, token);
        using var good = new SoftwareAuthenticator();
        using var claimed = await PasskeyFlows.ClaimAsync(browser, good, token);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
    }

    private static void Break(SoftwareAuthenticator authenticator, string broken)
    {
        switch (broken)
        {
            case "no user verification":
                authenticator.UserVerified = false;
                break;
            case "foreign origin":
                authenticator.Origin = "https://evil.test";
                break;
            case "sibling origin":
                authenticator.Origin = "https://sibling.vitalstream.test";
                break;
            default:
                authenticator.RpId = "evil.test";
                break;
        }
    }
}
