// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Linking Apple to an existing account: POST only, antiforgery, step-up, bound to the starting session. Synthetic accounts only.</summary>
[Trait("Db", "Postgres")]
public sealed class AppleLinkTests
{
    private const string LinkStart = "/auth/apple/link/start";

    [PostgresFact]
    public async Task Link_WithTokenAndStepUp_LinksBySubjectAndSignsInLater()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(apple.Host);
        using var owner = browser;
        await AppleHost.UseAntiforgeryAsync(owner);
        var subject = AppleHost.NewSubject();

        var (state, nonce) = await AppleHost.StartAsync(owner, LinkStart);
        using var callback = await AppleHost.CallbackAsync(owner, state, apple.Code(subject, nonce));

        Assert.Equal("linked", AppleHost.Outcome(callback));
        await using (var context = apple.Host.Contexts.For(userId))
        {
            var linked = await context.AppleAccounts.SingleAsync();
            Assert.Equal(subject, linked.Subject);
            Assert.True(linked.IsPrivateEmail);
            Assert.Contains(await context.Notices.ToListAsync(), n => n.Kind == NoticeKind.AppleLinked);
        }

        using var later = apple.Host.NewBrowser();
        (state, nonce) = await AppleHost.StartAsync(later);
        using var signIn = await AppleHost.CallbackAsync(later, state, apple.Code(subject, nonce));
        Assert.Equal("signedin", AppleHost.Outcome(signIn));
    }

    [PostgresFact]
    public async Task LinkWithoutAntiforgeryToken_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var (_, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(apple.Host);
        using var owner = browser;

        using var missing = await owner.PostAsync(LinkStart);
        owner.Headers["X-CSRF-TOKEN"] = "forged-token";
        using var forged = await owner.PostAsync(LinkStart);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Null(owner.Cookie(Authentication.Apple.AppleFlowCookie.Name));
    }

    [PostgresFact]
    public async Task Link_OfAPhoneKeyedAccount_SaysPhoneKeys_EvenWithAFreshPasskey()
    {
        await using var apple = AppleHost.Start();
        var moved = await Devices.CredentialGrantFlows.MovedWithClientsAsync(apple.Host);
        using var browser = await IdentityFlows.SignedInAsync(apple.Host, moved.UserId);
        await AppleHost.UseAntiforgeryAsync(browser);

        using var response = await browser.PostAsync(LinkStart);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("phone_keys", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
    }

    [PostgresFact]
    public async Task LinkWithoutStepUp_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(apple.Host, userId, SignInMethod.Apple);
        await AppleHost.UseAntiforgeryAsync(browser);

        using var response = await browser.PostAsync(LinkStart);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PostgresFact]
    public async Task LinkByGet_DoesNotExist()
    {
        await using var apple = AppleHost.Start();
        var (_, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(apple.Host);
        using var owner = browser;

        using var response = await owner.GetAsync(LinkStart);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [PostgresFact]
    public async Task LinkAfterTheStartingSessionEnded_IsRefused()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(apple.Host);
        using var owner = browser;
        await AppleHost.UseAntiforgeryAsync(owner);
        var (state, nonce) = await AppleHost.StartAsync(owner, LinkStart);
        (await owner.PostAsync("/auth/logout")).Dispose();

        using var callback = await AppleHost.CallbackAsync(owner, state, apple.Code(AppleHost.NewSubject(), nonce));

        Assert.Equal("refused", AppleHost.Outcome(callback));
        await using var context = apple.Host.Contexts.For(userId);
        Assert.False(await context.AppleAccounts.AnyAsync());
    }

    [PostgresFact]
    public async Task AppleAccountLinkedElsewhere_IsNotMoved()
    {
        await using var apple = AppleHost.Start();
        var otherId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(otherId, subject);
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(apple.Host);
        using var owner = browser;
        await AppleHost.UseAntiforgeryAsync(owner);

        var (state, nonce) = await AppleHost.StartAsync(owner, LinkStart);
        using var callback = await AppleHost.CallbackAsync(owner, state, apple.Code(subject, nonce));

        Assert.Equal("linkrefused", AppleHost.Outcome(callback));
        await using var context = apple.Host.Contexts.For(null);
        Assert.Equal(otherId, (await context.AppleAccounts.IgnoreQueryFilters().SingleAsync()).UserId);
        Assert.NotEqual(otherId, userId);
    }
}
