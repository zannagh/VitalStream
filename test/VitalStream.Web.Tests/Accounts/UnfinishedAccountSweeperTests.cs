// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.DeletionWorkerTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Accounts whose setup did not finish are deleted 7 days after their creation, and nothing else is.</summary>
[Trait("Db", "Postgres")]
public sealed class UnfinishedAccountSweeperTests
{
    [PostgresFact]
    public async Task UnfinishedOwnerClaim_IsDeletedAfterSevenDays_NotBefore_AndTheInstanceIsClaimableAgain()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);

        host.Clock.Advance(UnfinishedAccountSweeper.Lifetime - TimeSpan.FromSeconds(1));
        await SweepAsync(host);
        await RunWorkerAsync(host);
        Assert.NotEqual(0, await RowsAsync(host, userId));
        Assert.False(Anchors(host).HasDeleteRequest(userId));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await SweepAsync(host);
        await RunWorkerAsync(host);

        Assert.Equal(0, await RowsAsync(host, userId));
        Assert.True(Anchors(host).IsDeleted(userId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/auth/me")).StatusCode);
        File.Delete(host.TokenFile);
        var issuer = host.Factory.Services.GetServices<IHostedService>().OfType<SetupTokenIssuer>().Single();
        Assert.False(await issuer.RunOnceAsync(replaceLive: false, CancellationToken.None));
        using var again = host.NewBrowser();
        using var key = new SoftwareAuthenticator();
        using var claimed = await PasskeyFlows.ClaimAsync(again, key, await host.SetupTokenAsync());
        claimed.EnsureSuccessStatusCode();
    }

    [PostgresFact]
    public async Task ReadyAccounts_AreNeverSwept_HoweverOld()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, _) = await PhoneSetupFlows.OwnerAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.Ready));
        }

        host.Clock.Advance(TimeSpan.FromDays(400));
        await SweepAsync(host);
        await RunWorkerAsync(host);

        Assert.NotEqual(0, await RowsAsync(host, userId));
        Assert.False(Anchors(host).HasDeleteRequest(userId));
    }

    [PostgresFact]
    public async Task OldAccount_ThatWentBackToSetupRecently_IsNotSwept()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, _) = await PhoneSetupFlows.OwnerAsync(host);
        host.Clock.Advance(TimeSpan.FromDays(29));
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u
                .SetProperty(x => x.AccountState, AccountState.AwaitingPhone)
                .SetProperty(x => x.AccountStateSince, host.Clock.GetUtcNow()));
        }

        host.Clock.Advance(TimeSpan.FromDays(1));
        await SweepAsync(host);
        await RunWorkerAsync(host);

        Assert.NotEqual(0, await RowsAsync(host, userId));
        Assert.False(Anchors(host).HasDeleteRequest(userId));
    }

    [PostgresFact]
    public async Task PendingAccount_CanDeleteItself_ThroughTheSetupGuard()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        Assert.Equal(HttpStatusCode.Conflict, (await browser.GetAsync("/account/webhooks")).StatusCode);

        await DeletionRequestTests.RequestAsync(browser);
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(host);

        Assert.Equal(0, await RowsAsync(host, userId));
        Assert.True(Anchors(host).IsDeleted(userId));
    }

    private static Task SweepAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<UnfinishedAccountSweeper>().Single().RunOnceAsync(CancellationToken.None);

    private static ManifestAnchors Anchors(IdentityHost host) => host.Factory.Services.GetRequiredService<ManifestAnchors>();
}
