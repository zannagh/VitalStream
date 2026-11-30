// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class SessionTests
{
    [PostgresFact]
    public async Task Session_IdentifiesItsAccount_AndOnlyItsHashIsStored()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);

        var me = await (await browser.GetAsync("/auth/me")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(userId, me.GetProperty("id").GetGuid());
        Assert.True(me.GetProperty("isOwner").GetBoolean());
        await using var context = host.Contexts.For(userId);
        var stored = await context.Sessions.SingleAsync();
        Assert.Equal(host.TokenHashes.Session(browser.Session!), stored.IdHash);
        Assert.Equal(SessionPolicy.TokenBytes, Base64Url.DecodeFromChars(browser.Session).Length);
    }

    [PostgresFact]
    public async Task IdleSession_Expires_AndItsCookieIsCleared()
    {
        await using var host = IdentityHost.Start();
        using var browser = await SignedInAsync(host);

        host.Clock.Advance(SessionPolicy.IdleTimeout + TimeSpan.FromSeconds(1));
        using var me = await browser.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Null(browser.Session);
        Assert.Contains("expires=thu, 01 jan 1970", browser.LastSetCookie!.ToLowerInvariant(), StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ActiveSession_EndsAfterItsAbsoluteLifetime()
    {
        await using var host = IdentityHost.Start();
        using var browser = await SignedInAsync(host);
        var step = SessionPolicy.IdleTimeout - TimeSpan.FromMinutes(10);

        var elapsed = TimeSpan.Zero;
        while (elapsed + step < SessionPolicy.Lifetime)
        {
            host.Clock.Advance(step);
            elapsed += step;
            using var alive = await browser.GetAsync("/auth/me");
            Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        }

        host.Clock.Advance(SessionPolicy.Lifetime - elapsed);
        using var me = await browser.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [PostgresFact]
    public async Task Logout_EndsTheSessionOnTheServer()
    {
        await using var host = IdentityHost.Start();
        using var browser = await SignedInAsync(host);
        var token = browser.Session;

        (await browser.PostAsync("/auth/logout")).EnsureSuccessStatusCode();
        browser.Session = token;
        using var me = await browser.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [PostgresFact]
    public async Task RevokingAnotherOwnSession_SignsThatBrowserOut()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var laptop = await IdentityFlows.SignedInAsync(host, userId);
        using var phone = await IdentityFlows.SignedInAsync(host, userId);
        var phoneSession = await CurrentSessionIdAsync(phone);

        using var revoked = await laptop.DeleteAsync($"/auth/sessions/{phoneSession}");
        using var phoneView = await phone.GetAsync("/auth/me");
        using var laptopView = await laptop.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, phoneView.StatusCode);
        Assert.Equal(HttpStatusCode.OK, laptopView.StatusCode);
    }

    [PostgresFact]
    public async Task AnotherAccountsSession_CanNeitherBeSeenNorRevoked()
    {
        await using var host = IdentityHost.Start();
        var ownerId = await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);
        var memberId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var owner = await IdentityFlows.SignedInAsync(host, ownerId);
        using var member = await IdentityFlows.SignedInAsync(host, memberId);
        var ownerSession = await CurrentSessionIdAsync(owner);

        using var revoke = await member.DeleteAsync($"/auth/sessions/{ownerSession}");
        var memberSessions = await (await member.GetAsync("/auth/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        var me = await (await member.GetAsync("/auth/me")).Content.ReadFromJsonAsync<JsonElement>();
        using var ownerView = await owner.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.NotFound, revoke.StatusCode);
        Assert.Single(memberSessions.EnumerateArray());
        Assert.DoesNotContain(memberSessions.EnumerateArray(), s => s.GetProperty("id").GetGuid() == ownerSession);
        Assert.Equal(memberId, me.GetProperty("id").GetGuid());
        Assert.False(me.GetProperty("isOwner").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, ownerView.StatusCode);
    }

    [PostgresFact]
    public async Task WithoutSession_AccountEndpointsAnswer401()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/auth/sessions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync($"/auth/sessions/{Guid.NewGuid()}")).StatusCode);
    }

    [PostgresTheory]
    [InlineData("unknown")]
    [InlineData("malformed")]
    public async Task UnknownCookie_IsClearedAndGivesNoSession(string kind)
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();
        browser.Session = kind == "unknown" ? SecretTokens.New(SessionPolicy.TokenBytes) : "not.a.token!!";

        using var me = await browser.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Null(browser.Session);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("https://evil.test")]
    [InlineData("https://sibling.vitalstream.test")]
    public async Task StateChanges_FromAnotherOrigin_AreRefusedEvenWithASession(string? origin)
    {
        await using var host = IdentityHost.Start();
        using var browser = await SignedInAsync(host);
        var session = await CurrentSessionIdAsync(browser);
        browser.Origin = origin;

        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync($"/auth/sessions/{session}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/auth/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/auth/me")).StatusCode);
    }

    private static async Task<Browser> SignedInAsync(IdentityHost host)
    {
        return await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));
    }

    private static async Task<Guid> CurrentSessionIdAsync(Browser browser)
    {
        var sessions = await (await browser.GetAsync("/auth/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        return sessions.EnumerateArray().Single(s => s.GetProperty("current").GetBoolean()).GetProperty("id").GetGuid();
    }
}
