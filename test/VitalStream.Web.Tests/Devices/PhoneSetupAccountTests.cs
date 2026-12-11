// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Accounts made with phone setup on: awaiting their phone, with the opt-in in the anchor before they exist.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupAccountTests
{
    [PostgresFact]
    public async Task ClaimAndSignUp_MakeAccountsAwaitingTheirPhone_ThatTakeNoServerManifest()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled, ("VitalStream:SignUp:PublicEnabled", "true"));
        var (owner, _) = await PhoneSetupFlows.OwnerAsync(host);
        using var browser = host.NewBrowser();
        using var key = new SoftwareAuthenticator();
        using var signedUp = await InviteTests.SignUpAsync(browser, key, code: null);
        signedUp.EnsureSuccessStatusCode();
        var member = (await signedUp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();

        foreach (var userId in new[] { owner, member })
        {
            var user = await UserAsync(host, userId);
            Assert.Equal((KeyAuthority.Phone, AccountState.AwaitingPhone), (user.KeyAuthority, user.AccountState));
            Assert.Null(user.Manifest);
            Assert.True(anchors.HoldsNoManifest(userId));
            Assert.Null(anchors.Check(userId, Signed(userId, 1)));
            Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Signed(userId, 1)));
        }
    }

    [PostgresFact]
    public async Task WithoutTheFlag_AccountsAreMadeAsBefore_AndTheSetupEndpointsAnswer404()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host, consent: false);
        using var phone = SyntheticPhone.Unenrolled(host);

        using var qr = await browser.PostAsync("/account/setup/qr");
        using var enrol = await phone.EnrolForSetupAsync("AAAAAAAAAAAAAAAAAAAAAA");

        var user = await UserAsync(host, userId);
        Assert.Equal((KeyAuthority.Server, AccountState.Ready), (user.KeyAuthority, user.AccountState));
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().HoldsNoManifest(userId));
        Assert.Equal(HttpStatusCode.NotFound, qr.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, enrol.StatusCode);
    }

    [PostgresFact]
    public async Task AccountFlippedInTheDatabase_GetsNoSetupCode_WithoutTheAnchorsOptIn()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u
                .SetProperty(x => x.KeyAuthority, KeyAuthority.Phone)
                .SetProperty(x => x.AccountState, AccountState.AwaitingPhone));
        }

        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var qr = await browser.PostAsync("/account/setup/qr");

        Assert.Equal(HttpStatusCode.Conflict, qr.StatusCode);
    }

    internal static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }
}
