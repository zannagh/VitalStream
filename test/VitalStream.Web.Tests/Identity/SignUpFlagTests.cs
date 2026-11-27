// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class SignUpFlagTests
{
    private static readonly (string, string) PublicSignUp = ("VitalStream:SignUp:PublicEnabled", "true");

    [PostgresFact]
    public async Task FlagOff_WithoutInvite_NoAccountCanBeStarted()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();

        using var response = await browser.PostAsync("/auth/signup", new { name = "Uninvited" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task FlagOn_AnyoneCanSignUp_AsAMember()
    {
        await using var host = IdentityHost.Start(PublicSignUp);
        using var browser = host.NewBrowser();
        using var key = new SoftwareAuthenticator();

        using var response = await InviteTests.SignUpAsync(browser, key, code: null);
        using var invite = await browser.PostAsync("/auth/invites");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, invite.StatusCode);
    }

    [PostgresFact]
    public async Task FlagOn_SignUpsAreRateLimitedPerClient()
    {
        await using var host = IdentityHost.Start(PublicSignUp);
        using var browser = host.NewBrowser();

        for (var i = 0; i < IdentityLimiters.SignUpsPerHour; i++)
        {
            using var allowed = await browser.PostAsync("/auth/signup", new { name = "Burst" });
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await browser.PostAsync("/auth/signup", new { name = "Burst" });

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [PostgresFact]
    public async Task FlagOn_MalformedInviteIsStillRefused()
    {
        await using var host = IdentityHost.Start(PublicSignUp);

        using var response = await host.NewBrowser().PostAsync("/auth/signup", new { inviteCode = "x!", name = "Odd" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
