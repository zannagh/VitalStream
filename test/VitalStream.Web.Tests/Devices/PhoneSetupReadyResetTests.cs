// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The reset of a ready account whose phone holds the keys (phone and kit lost) sends it back to
/// awaiting its phone: the phones go, no server manifest can be taken, and a new phone makes a new genesis.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupReadyResetTests
{
    [PostgresFact]
    public async Task Reset_SendsTheReadyAccountBackToSetup_AndANewPhoneMakesANewGenesis()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await ReadyAsync(host);
        await ResetAsync(host, userId);

        await using (var context = host.Contexts.For(userId))
        {
            var user = await context.Users.AsNoTracking().SingleAsync();
            Assert.Equal(AccountState.AwaitingPhone, user.AccountState);
            Assert.True((host.Clock.GetUtcNow() - user.AccountStateSince).Duration() < TimeSpan.FromMilliseconds(1));
            Assert.Null(user.PhonePin);
            Assert.Equal(0, await context.Devices.CountAsync(d => d.RevokedAt == null));
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeviceUnpaired && n.DeviceId == phone.DeviceId));
            Assert.Equal(0, await context.PhoneKeySeals.CountAsync());
        }

        Assert.DoesNotContain(host.Factory.Services.GetRequiredService<DeviceGrants>().GrantedBefore(DateTimeOffset.MaxValue), g => g.UserId == userId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(PhoneAccounts.ManifestRead)).StatusCode);
        await AssertNoServerManifestAsync(host, userId);

        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal("awaiting_phone", (await StateAsync(signedIn)).GetProperty("state").GetString());
        using var next = await PhoneSetupFlows.EnrolledAsync(host, signedIn);
        await AssertNoServerManifestAsync(host, userId);
        using var chain = new SyntheticPhoneChain(userId, next.DeviceId);
        using var completed = await PhoneSetupFlows.CompleteAsync(next, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal("ready", (await StateAsync(signedIn)).GetProperty("state").GetString());
        var manifest = await (await next.GetAsync(PhoneAccounts.ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.String, manifest.GetProperty("manifest").ValueKind);
        await AssertNoServerManifestAsync(host, userId);
    }

    [PostgresFact]
    public async Task ResetOwner_WasReadyOnce_IsNeverSwept_EvenThirtyDaysLater()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _) = await ReadyAsync(host);
        await ResetAsync(host, userId);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();

        host.Clock.Advance(TimeSpan.FromDays(30));
        await SweepAsync(host);

        Assert.False(anchors.HasDeleteRequest(userId));
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        Assert.True(user.IsOwner);
        Assert.Equal(AccountState.AwaitingPhone, user.AccountState);
        Assert.NotNull(user.FirstReadyAt);
        Assert.Null(user.DeleteDueAt);
    }

    [PostgresFact]
    public async Task MovedAccount_Reset_ClearsTheMove_AndTakesANewGenesis()
    {
        await using var host = IdentityHost.Start();
        var moved = await CredentialGrantFlows.MovedWithClientsAsync(host);
        var userId = moved.UserId;

        // As an earlier server left a move from its own manifest: the last server manifest and the moved mark.
        AnchorFileEntries.RecordInHost(host, userId, entry =>
            (entry.Committed, entry.MovedAtCounter, entry.MovedAt) = (AnchorFileEntries.ServerManifest(1), 1, host.Clock.GetUtcNow()));
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.IsMoved(userId));
        await ResetAsync(host, userId);

        Assert.Equal(AccountState.AwaitingPhone, (await PhoneSetupAccountTests.UserAsync(host, userId)).AccountState);
        Assert.False(anchors.IsMoved(userId));
        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));

        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        await PhoneSetupFlows.ConsentAsync(signedIn);
        using var next = await PhoneSetupFlows.EnrolledAsync(host, signedIn);
        using var chain = new SyntheticPhoneChain(userId, next.DeviceId);
        using var completed = await PhoneSetupFlows.CompleteAsync(next, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(AccountState.Ready, (await PhoneSetupAccountTests.UserAsync(host, userId)).AccountState);
        Assert.False(anchors.HoldsNoManifest(userId));
        await AssertNoServerManifestAsync(host, userId);
    }

    /// <summary>A ready account made by phone setup: owner, setup phone and its genesis.</summary>
    internal static async Task<(Guid UserId, Browser Browser, SyntheticPhone Phone)> ReadyAsync(IdentityHost host)
    {
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        (await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))))).EnsureSuccessStatusCode();
        return (userId, browser, phone);
    }

    // Asked from a fresh sign-in and carried out once the delay has run.
    internal static async Task ResetAsync(IdentityHost host, Guid userId)
    {
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var asked = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        host.Clock.Advance(AccountReset.Delay);
        await PhoneSetupResetTests.RunResetsAsync(host);
    }

    // The row holds no server manifest, so the account reads as phone-keyed.
    private static async Task AssertNoServerManifestAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Null(await context.Users.Select(u => u.Manifest).SingleAsync());
    }

    private static async Task<JsonElement> StateAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/account/setup");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task SweepAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<UnfinishedAccountSweeper>().Single().RunOnceAsync(CancellationToken.None);
}
