// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class LoginTests
{
    [PostgresFact]
    public async Task Passkey_SignsInInANewBrowser()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = await ClaimedAsync(host);
        using var browser = host.NewBrowser();

        using var login = await PasskeyFlows.LoginAsync(browser, authenticator);
        using var me = await browser.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [PostgresFact]
    public async Task LoginCeremony_CannotBeReplayed()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = await ClaimedAsync(host);
        using var browser = host.NewBrowser();
        var started = await PasskeyFlows.StartLoginAsync(browser);
        var body = PasskeyFlows.Finish(started, authenticator.Get(started.GetProperty("options")));
        (await browser.PostAsync("/auth/login", body)).EnsureSuccessStatusCode();

        using var attacker = host.NewBrowser();
        using var replayed = await attacker.PostAsync("/auth/login", body);

        Assert.Equal(HttpStatusCode.BadRequest, replayed.StatusCode);
        Assert.Null(attacker.Session);
    }

    [PostgresFact]
    public async Task OldAssertion_DoesNotAnswerANewChallenge()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = await ClaimedAsync(host);
        using var browser = host.NewBrowser();
        var old = await PasskeyFlows.StartLoginAsync(browser);
        var signed = authenticator.Get(old.GetProperty("options"));
        var fresh = await PasskeyFlows.StartLoginAsync(browser);

        using var response = await browser.PostAsync("/auth/login", PasskeyFlows.Finish(fresh, signed));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task UnknownPasskey_IsRefused()
    {
        await using var host = IdentityHost.Start();
        using var owner = await ClaimedAsync(host);
        using var stranger = new SoftwareAuthenticator { UserHandle = owner.UserHandle };
        using var browser = host.NewBrowser();

        using var response = await PasskeyFlows.LoginAsync(browser, stranger);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task PasskeyClaimingAnotherAccountsUserHandle_IsRefused()
    {
        await using var host = IdentityHost.Start();
        using var owner = await ClaimedAsync(host);
        using var member = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host.Contexts, member);
        member.UserHandle = owner.UserHandle;
        using var browser = host.NewBrowser();

        using var response = await PasskeyFlows.LoginAsync(browser, member);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresTheory]
    [InlineData("no user handle")]
    [InlineData("no user verification")]
    [InlineData("foreign origin")]
    [InlineData("counter went back")]
    public async Task Assertion_ThatBreaksAWebAuthnRule_IsRefused(string broken)
    {
        await using var host = IdentityHost.Start();
        using var authenticator = await ClaimedAsync(host);
        using var browser = host.NewBrowser();
        authenticator.Counter = 10;
        (await PasskeyFlows.LoginAsync(browser, authenticator)).EnsureSuccessStatusCode();
        switch (broken)
        {
            case "no user handle":
                authenticator.UserHandle = null;
                break;
            case "no user verification":
                authenticator.UserVerified = false;
                break;
            case "foreign origin":
                authenticator.Origin = "https://evil.test";
                break;
            default:
                authenticator.Counter = 3;
                break;
        }

        using var response = await PasskeyFlows.LoginAsync(host.NewBrowser(), authenticator);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task PlantedSessionCookie_IsReplacedAtLogin_AndStopsWorking()
    {
        await using var host = IdentityHost.Start();
        using var victimKey = await ClaimedAsync(host);
        using var attackerKey = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host.Contexts, attackerKey);
        using var attacker = host.NewBrowser();
        (await PasskeyFlows.LoginAsync(attacker, attackerKey)).EnsureSuccessStatusCode();
        using var victim = host.NewBrowser();
        victim.Session = attacker.Session;

        (await PasskeyFlows.LoginAsync(victim, victimKey)).EnsureSuccessStatusCode();
        using var attackerView = await attacker.GetAsync("/auth/me");

        Assert.NotEqual(attacker.Session, victim.Session);
        Assert.Equal(HttpStatusCode.Unauthorized, attackerView.StatusCode);
    }

    /// <summary>An instance claimed by the returned authenticator.</summary>
    internal static async Task<SoftwareAuthenticator> ClaimedAsync(IdentityHost host)
    {
        var authenticator = new SoftwareAuthenticator();
        using var browser = host.NewBrowser();
        (await PasskeyFlows.ClaimAsync(browser, authenticator, await host.SetupTokenAsync())).EnsureSuccessStatusCode();
        return authenticator;
    }
}
