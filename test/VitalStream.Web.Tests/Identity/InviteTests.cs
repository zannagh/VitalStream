// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class InviteTests
{
    [PostgresFact]
    public async Task Invite_CreatesAMemberAccount_AndIsStoredOnlyAsAHash()
    {
        await using var host = IdentityHost.Start();
        using var owner = await OwnerAsync(host);
        var code = await InviteAsync(owner);
        using var browser = host.NewBrowser();
        using var key = new SoftwareAuthenticator();

        using var signedUp = await SignUpAsync(browser, key, code);
        var me = await (await browser.GetAsync("/auth/me")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, signedUp.StatusCode);
        Assert.False(me.GetProperty("isOwner").GetBoolean());
        await using var context = host.Contexts.For(null);
        var row = await context.OneTimeTokens.IgnoreQueryFilters().SingleAsync(t => t.Purpose == TokenPurpose.Invite);
        Assert.Equal(host.TokenHashes.Code(code), row.IdHash);
        Assert.NotNull(row.UsedAt);
        Assert.DoesNotContain(code, host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(code, host.Spans.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task UsedInvite_IsRefused_AndOfTwoCeremoniesOnlyOneFinishes()
    {
        await using var host = IdentityHost.Start();
        using var owner = await OwnerAsync(host);
        var code = await InviteAsync(owner);
        using var first = host.NewBrowser();
        using var second = host.NewBrowser();
        using var firstKey = new SoftwareAuthenticator();
        using var secondKey = new SoftwareAuthenticator();
        var firstStart = await first.PostForJsonAsync("/auth/signup", new { inviteCode = code, name = "First" });
        var secondStart = await second.PostForJsonAsync("/auth/signup", new { inviteCode = code, name = "Second" });

        using var won = await PasskeyFlows.FinishRegistrationAsync(first, firstKey, firstStart);
        using var lost = await PasskeyFlows.FinishRegistrationAsync(second, secondKey, secondStart);
        using var again = await host.NewBrowser().PostAsync("/auth/signup", new { inviteCode = code, name = "Third" });

        Assert.Equal(HttpStatusCode.OK, won.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, lost.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [PostgresFact]
    public async Task ExpiredInvite_IsRefused()
    {
        await using var host = IdentityHost.Start();
        using var owner = await OwnerAsync(host);
        var code = await InviteAsync(owner);
        host.Clock.Advance(Invites.Lifetime + TimeSpan.FromSeconds(1));

        using var response = await host.NewBrowser().PostAsync("/auth/signup", new { inviteCode = code, name = "Late" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task OnlyTheOwner_CreatesInvites()
    {
        await using var host = IdentityHost.Start();
        using var owner = await OwnerAsync(host);
        using var member = host.NewBrowser();
        using var key = new SoftwareAuthenticator();
        using var signedUp = await SignUpAsync(member, key, await InviteAsync(owner));
        await ReadyAsync(host, signedUp);

        using var asMember = await member.PostAsync("/auth/invites");
        using var anonymous = await host.NewBrowser().PostAsync("/auth/invites");

        Assert.Equal(HttpStatusCode.Forbidden, asMember.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [PostgresFact]
    public async Task TokensOfOnePurpose_DoNotWorkForAnother()
    {
        await using var host = IdentityHost.Start();
        var setupToken = await host.SetupTokenAsync();
        using var browser = host.NewBrowser();

        using var setupAsInvite = await browser.PostAsync("/auth/signup", new { inviteCode = setupToken, name = "Mixed" });
        using var owner = await OwnerAsync(host, setupToken);
        var code = await InviteAsync(owner);
        using var inviteAsSetup = await browser.PostAsync("/auth/claim", new { setupToken = code, name = "Mixed" });

        Assert.Equal(HttpStatusCode.BadRequest, setupAsInvite.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, inviteAsSetup.StatusCode);
    }

    /// <summary>The owner who claimed the instance, ready as if its phone had finished setup (only a ready owner invites).</summary>
    internal static async Task<Browser> OwnerAsync(IdentityHost host, string? setupToken = null)
    {
        using var key = new SoftwareAuthenticator();
        var browser = host.NewBrowser();
        using var claimed = await PasskeyFlows.ClaimAsync(browser, key, setupToken ?? await host.SetupTokenAsync());
        await ReadyAsync(host, claimed);
        return browser;
    }

    /// <summary>Marks the account a passkey ceremony just made ready, as if its phone had finished setup.</summary>
    internal static async Task ReadyAsync(IdentityHost host, HttpResponseMessage created)
    {
        created.EnsureSuccessStatusCode();
        var userId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.Ready));
    }

    internal static async Task<string> InviteAsync(Browser owner)
    {
        return (await owner.PostForJsonAsync("/auth/invites")).GetProperty("code").GetString()!;
    }

    internal static async Task<HttpResponseMessage> SignUpAsync(Browser browser, SoftwareAuthenticator key, string? code)
    {
        var started = await browser.PostForJsonAsync("/auth/signup", new { inviteCode = code, name = "Synthetic Member" });
        return await PasskeyFlows.FinishRegistrationAsync(browser, key, started);
    }
}
