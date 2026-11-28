// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Core.Tests;
using VitalStream.Web.Identity;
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
    public async Task InvitedSignUps_DoNotDrawFromTheOpenSignUpBudget()
    {
        await using var host = IdentityHost.Start(PublicSignUp);
        using var owner = await InviteTests.OwnerAsync(host);
        using var browser = host.NewBrowser();
        for (var i = 0; i < IdentityLimiters.SignUpsPerHour; i++)
        {
            (await browser.PostAsync("/auth/signup", new { name = "Burst" })).EnsureSuccessStatusCode();
        }

        using var uninvited = await browser.PostAsync("/auth/signup", new { name = "Burst" });
        using var key = new SoftwareAuthenticator();
        using var invited = await InviteTests.SignUpAsync(browser, key, await InviteTests.InviteAsync(owner));

        Assert.Equal(HttpStatusCode.TooManyRequests, uninvited.StatusCode);
        Assert.Equal(HttpStatusCode.OK, invited.StatusCode);
    }

    [PostgresFact]
    public async Task InstanceWideCap_IsChargedWhenASignUpFinishes_NotWhenItStarts()
    {
        await using var host = IdentityHost.Start(
            services => services.Replace(ServiceDescriptor.Singleton(new OpenSignUpLimiter(perHour: 1))),
            PublicSignUp);
        await host.NewBrowser().PostForJsonAsync("/auth/signup", new { name = "Abandoned" });
        await host.NewBrowser().PostForJsonAsync("/auth/signup", new { name = "Abandoned" });
        using var firstKey = new SoftwareAuthenticator();
        using var secondKey = new SoftwareAuthenticator();

        using var first = await InviteTests.SignUpAsync(host.NewBrowser(), firstKey, code: null);
        using var second = await InviteTests.SignUpAsync(host.NewBrowser(), secondKey, code: null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [PostgresFact]
    public async Task FlagOn_MalformedInviteIsStillRefused()
    {
        await using var host = IdentityHost.Start(PublicSignUp);

        using var response = await host.NewBrowser().PostAsync("/auth/signup", new { inviteCode = "x!", name = "Odd" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
