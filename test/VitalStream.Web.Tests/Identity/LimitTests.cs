// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Authentication;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class LimitTests
{
    [PostgresFact]
    public async Task AuthBudget_LimitsAnonymousRequests()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();

        for (var i = 0; i < IdentityLimiters.AuthRequestsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/auth/logout")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.PostAsync("/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.GetAsync("/auth/me")).StatusCode);
    }

    [PostgresFact]
    public async Task SignedInReads_DoNotUseUpTheAuthBudget()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        for (var i = 0; i < IdentityLimiters.AuthRequestsPerMinute + 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/auth/sessions")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/auth/logout")).StatusCode);
    }

    [PostgresFact]
    public async Task ValidSessions_AreNeverChargedForLookups()
    {
        await using var host = IdentityHost.Start();
        using var browser = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        for (var i = 0; i < IdentityLimiters.SessionLookupsPerMinute + 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/alive")).StatusCode);
        }

        browser.Session = SecretTokens.New(32);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/alive")).StatusCode);
    }

    [PostgresFact]
    public async Task RandomSessionCookies_AreLimitedBeforeTheyAreLookedUp()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();

        for (var i = 0; i < IdentityLimiters.SessionLookupsPerMinute; i++)
        {
            browser.Session = SecretTokens.New(32);
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/alive")).StatusCode);
        }

        browser.Session = SecretTokens.New(32);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.GetAsync("/alive")).StatusCode);
    }
}
