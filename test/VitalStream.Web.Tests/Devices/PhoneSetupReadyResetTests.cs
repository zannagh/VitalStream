// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// With phone setup on, the reset of a ready account whose phone holds the keys (phone and kit lost) sends it back to
/// awaiting its phone: the phones go, no server manifest can be taken, and a new phone makes a new genesis.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupReadyResetTests
{
    [PostgresFact]
    public async Task Reset_SendsTheReadyAccountBackToSetup_AndANewPhoneMakesANewGenesis()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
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
        AssertNoServerManifest(host, userId);

        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal("awaiting_phone", (await StateAsync(signedIn)).GetProperty("state").GetString());
        using var next = await PhoneSetupFlows.EnrolledAsync(host, signedIn);
        AssertNoServerManifest(host, userId);
        using var chain = new SyntheticPhoneChain(userId, next.DeviceId);
        using var completed = await PhoneSetupFlows.CompleteAsync(next, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal("ready", (await StateAsync(signedIn)).GetProperty("state").GetString());
        var manifest = await (await next.GetAsync(PhoneAccounts.ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.String, manifest.GetProperty("manifest").ValueKind);
        AssertNoServerManifest(host, userId);
    }

    [PostgresFact]
    public async Task ResetOwner_WasReadyOnce_IsNeverSwept_EvenThirtyDaysLater()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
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
    public async Task MovedAccount_ResetWithPhoneSetupOn_RefusesServerManifests_AndTakesANewGenesis()
    {
        await using var host = IdentityHost.Start();
        var moved = await CredentialGrantFlows.MovedWithClientsAsync(host);
        var userId = moved.UserId;
        var (counter, epoch) = await ServerHeadAsync(host, userId);

        // The operator turns phone setup on after the move, as for an account moved before it existed.
        host.Factory.Services.GetRequiredService<IOptions<PhoneSetupOptions>>().Value.Enabled = true;
        await ResetAsync(host, userId);

        Assert.Equal(AccountState.AwaitingPhone, (await PhoneSetupAccountTests.UserAsync(host, userId)).AccountState);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));
        Assert.Null(anchors.Check(userId, Signed(userId, counter + 1)));
        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Fresh(userId, counter + 1, epoch + 1)));

        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        await PhoneSetupFlows.ConsentAsync(signedIn);
        using var next = await PhoneSetupFlows.EnrolledAsync(host, signedIn);
        using var chain = new SyntheticPhoneChain(userId, next.DeviceId);
        using var completed = await PhoneSetupFlows.CompleteAsync(next, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))));

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(AccountState.Ready, (await PhoneSetupAccountTests.UserAsync(host, userId)).AccountState);
        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Fresh(userId, counter + 1, epoch + 1)));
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
    private static async Task ResetAsync(IdentityHost host, Guid userId)
    {
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var asked = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        host.Clock.Advance(AccountReset.Delay);
        await PhoneSetupResetTests.RunResetsAsync(host);
    }

    // Neither adopted from the database nor proposed: the anchor still holds the opt-in.
    private static void AssertNoServerManifest(IdentityHost host, Guid userId)
    {
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.Null(anchors.Check(userId, Signed(userId, 1)));
        Assert.Throws<InvalidOperationException>(() => anchors.Propose(userId, Signed(userId, 1)));
    }

    private static async Task<JsonElement> StateAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/account/setup");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<(long Counter, int Epoch)> ServerHeadAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        return (user.ManifestCounter, user.KeyEpoch);
    }

    private static Task SweepAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<UnfinishedAccountSweeper>().Single().RunOnceAsync(CancellationToken.None);
}
