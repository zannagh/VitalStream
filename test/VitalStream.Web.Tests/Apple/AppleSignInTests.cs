// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Apple;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Signing in with Apple on the web, end to end against a fake Apple. Synthetic accounts only.</summary>
[Trait("Db", "Postgres")]
public sealed class AppleSignInTests
{
    [PostgresFact]
    public async Task LinkedAccount_SignsInWithAFreshSessionAndEndsTheOldOne()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        var otherId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(apple.Host, otherId);
        var oldSession = browser.Session;

        var (state, nonce) = await AppleHost.StartAsync(browser);
        using var callback = await AppleHost.CallbackAsync(browser, state, apple.Code(subject, nonce));

        Assert.Equal("signedin", AppleHost.Outcome(callback));
        Assert.NotEqual(oldSession, browser.Session);
        using var me = await browser.GetAsync("/auth/me");
        Assert.Contains(userId.ToString(), await me.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        browser.Session = oldSession;
        using var stale = await browser.GetAsync("/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);

        var exchange = Assert.Single(apple.Apple.TokenRequests);
        Assert.Equal(FakeApple.ServicesId, exchange["client_id"]);
        Assert.Equal(TestHost.PublicOrigin + AppleUrls.CallbackPath, exchange["redirect_uri"]);
        Assert.True(JsonWebToken.TryParse(exchange["client_secret"], out var secret) && secret.Algorithm == "ES256");
    }

    [PostgresFact]
    public async Task FlowSealedForALink_IsRefused_AndLinksNothing()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        using var scope = apple.Host.Factory.Services.CreateScope();
        var (flow, _) = scope.ServiceProvider.GetRequiredService<AppleFlowSealer>().Start(AppleIntent.Link, userId, [1], null);
        var code = apple.Code(subject, AppleFlowSealer.NonceFor(flow.Nonce));

        var result = await scope.ServiceProvider.GetRequiredService<AppleSignIn>()
            .CompleteWebAsync(flow, code, TestHost.PublicOrigin + AppleUrls.CallbackPath, CancellationToken.None);

        Assert.Equal(AppleOutcome.Refused, result.Outcome);
        Assert.Null(result.Session);
        await using var context = apple.Host.Contexts.For(null);
        Assert.False(await context.AppleAccounts.IgnoreQueryFilters().AnyAsync(a => a.Subject == subject));
    }

    [PostgresFact]
    public async Task LinkPlantedInTheDatabase_SignsNobodyIn_AndUpgradeMarkedRowsRaiseANotice()
    {
        // The test host starts without an anchor file, so tagging rows of existing accounts needs the operator's flag.
        await using var apple = AppleHost.Start(("VitalStream:Keys:RetagSignInRows", "true"));
        var upgrade = apple.Host.Factory.Services.GetRequiredService<VitalStream.Authentication.Accounts.RowTagUpgrade>();
        var earlyId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var early = AppleHost.NewSubject();
        await upgrade.RunOnceAsync(CancellationToken.None);
        File.Delete(upgrade.MarkerPath);
        await apple.LinkDirectlyAsync(earlyId, early, tagged: false);
        Assert.True(await upgrade.RunOnceAsync(CancellationToken.None));
        var victimId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var planted = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(victimId, planted, tagged: false);
        Assert.False(await upgrade.RunOnceAsync(CancellationToken.None));

        using var attacker = apple.Host.NewBrowser();
        var (state, nonce) = await AppleHost.StartAsync(attacker);
        using var refused = await AppleHost.CallbackAsync(attacker, state, apple.Code(planted, nonce));
        using var owner = apple.Host.NewBrowser();
        var (ownerState, ownerNonce) = await AppleHost.StartAsync(owner);
        using var accepted = await AppleHost.CallbackAsync(owner, ownerState, apple.Code(early, ownerNonce));

        Assert.NotEqual("signedin", AppleHost.Outcome(refused));
        Assert.Null(attacker.Session);
        Assert.Equal("signedin", AppleHost.Outcome(accepted));
        await using var context = apple.Host.Contexts.For(earlyId);
        Assert.Single(await context.Notices.Where(n => n.Kind == Core.Entities.NoticeKind.SignInMethodsTaggedAtUpgrade).ToListAsync());
    }

    [PostgresFact]
    public async Task ForgedState_IsRefusedBeforeTheCodeIsUsed()
    {
        await using var apple = AppleHost.Start();
        var subject = await LinkedSubjectAsync(apple);
        using var browser = apple.Host.NewBrowser();
        var (_, nonce) = await AppleHost.StartAsync(browser);

        using var callback = await AppleHost.CallbackAsync(browser, "forged-state", apple.Code(subject, nonce));

        Assert.Equal("refused", AppleHost.Outcome(callback));
        Assert.Null(browser.Session);
        Assert.Empty(apple.Apple.TokenRequests);
        Assert.Null(browser.Cookie(AppleFlowCookie.Name));
    }

    [PostgresFact]
    public async Task ReplayedState_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var subject = await LinkedSubjectAsync(apple);
        using var browser = apple.Host.NewBrowser();
        var (state, nonce) = await AppleHost.StartAsync(browser);
        var sealedFlow = browser.Cookie(AppleFlowCookie.Name);
        using (var first = await AppleHost.CallbackAsync(browser, state, apple.Code(subject, nonce)))
        {
            Assert.Equal("signedin", AppleHost.Outcome(first));
        }

        using var attacker = apple.Host.NewBrowser();
        attacker.SetCookie(AppleFlowCookie.Name, sealedFlow);
        using var replay = await AppleHost.CallbackAsync(attacker, state, apple.Code(subject, nonce));

        Assert.Equal("refused", AppleHost.Outcome(replay));
        Assert.Null(attacker.Session);
    }

    [PostgresFact]
    public async Task StateFromAnotherBrowser_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var subject = await LinkedSubjectAsync(apple);
        using var victim = apple.Host.NewBrowser();
        using var attacker = apple.Host.NewBrowser();
        await AppleHost.StartAsync(victim);
        var (attackerState, attackerNonce) = await AppleHost.StartAsync(attacker);

        // The attacker's own authorization, posted into the victim's browser (login CSRF).
        using var crossed = await AppleHost.CallbackAsync(victim, attackerState, apple.Code(subject, attackerNonce));
        using var cookieless = apple.Host.NewBrowser();
        using var withoutCookie = await AppleHost.CallbackAsync(cookieless, attackerState, apple.Code(subject, attackerNonce));

        Assert.Equal("refused", AppleHost.Outcome(crossed));
        Assert.Equal("refused", AppleHost.Outcome(withoutCookie));
        Assert.Null(victim.Session);
        Assert.Null(cookieless.Session);
    }

    [PostgresFact]
    public async Task WrongNonceOrAudience_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var subject = await LinkedSubjectAsync(apple);
        using var browser = apple.Host.NewBrowser();

        var (state, _) = await AppleHost.StartAsync(browser);
        using var wrongNonce = await AppleHost.CallbackAsync(browser, state, apple.Code(subject, AppleFlowSealer.NonceFor("another")));
        (state, var nonce) = await AppleHost.StartAsync(browser);
        using var wrongAudience = await AppleHost.CallbackAsync(browser, state, apple.Apple.IssueCode(apple.Apple.IdToken(subject, FakeApple.BundleId, nonce, apple.Host.Clock.Now)));

        Assert.Equal("refused", AppleHost.Outcome(wrongNonce));
        Assert.Equal("refused", AppleHost.Outcome(wrongAudience));
        Assert.Null(browser.Session);
    }

    [PostgresFact]
    public async Task EmailOnlyMatch_IsRefusedAndCreatesNothing()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        const string sharedAddress = "synthetic-shared@example.test";
        await apple.LinkDirectlyAsync(userId, AppleHost.NewSubject(), sharedAddress);
        using var browser = apple.Host.NewBrowser();
        var (state, nonce) = await AppleHost.StartAsync(browser);

        var code = apple.Code(AppleHost.NewSubject(), nonce, claims =>
        {
            claims["email"] = sharedAddress;
            claims["email_verified"] = "true";
            claims["is_private_email"] = "false";
        });
        using var callback = await AppleHost.CallbackAsync(browser, state, code);

        Assert.Equal("notlinked", AppleHost.Outcome(callback));
        Assert.Null(browser.Session);
        await using var context = apple.Host.Contexts.For(null);
        Assert.Equal(1, await context.AppleAccounts.IgnoreQueryFilters().CountAsync());
    }

    [PostgresFact]
    public async Task CancelledAtApple_EndsTheFlow()
    {
        await using var apple = AppleHost.Start();
        using var browser = apple.Host.NewBrowser();
        var (state, _) = await AppleHost.StartAsync(browser);

        using var callback = await AppleHost.CallbackAsync(browser, state, error: "user_cancelled_authorize");

        Assert.Equal("cancelled", AppleHost.Outcome(callback));
        Assert.Null(browser.Cookie(AppleFlowCookie.Name));
    }

    [PostgresFact]
    public async Task CorrelationCookie_IsHostOnlySecureAndCrossSiteOnly()
    {
        await using var apple = AppleHost.Start();
        using var browser = apple.Host.NewBrowser();
        await AppleHost.StartAsync(browser);

        var line = browser.LastSetCookieFor(AppleFlowCookie.Name)!;
        Assert.StartsWith("__Host-", line, StringComparison.Ordinal);
        Assert.Contains("secure", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=none", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", line, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task CallbackFromAnotherOrigin_IsRefused()
    {
        await using var apple = AppleHost.Start();
        using var browser = apple.Host.NewBrowser();
        var (state, _) = await AppleHost.StartAsync(browser);
        browser.Origin = "https://attacker.example";

        using var response = await browser.PostFormAsync(AppleUrls.CallbackPath, [new("state", state)]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private static async Task<string> LinkedSubjectAsync(AppleHost apple)
    {
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        return subject;
    }
}
