// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.NoticeTests;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Unpairing the phone that holds the keys from the web is held 24 hours, the phone may refuse it, and each step writes a
/// notice; other phones are unpaired at once. A recovery and a held unpairing never wait together, and a device a recovery
/// waits from is not unpaired from the web.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyPhoneUnpairTests
{
    private const string FeedPath = "/sync/v1/notices";
    private const string RefusePath = "/sync/v1/unpairing";

    [PostgresFact]
    public async Task ThePhoneWithTheKeys_IsUnpairedOnlyAfterADay_WithNotices_WhileAnotherPhoneGoesAtOnce()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        using var other = await SyntheticPhone.SeededAsync(host, userId);
        var due = host.Clock.GetUtcNow() + KeyPhoneUnpairs.Wait;

        Assert.Equal(due, await HeldDueAtAsync(await browser.DeleteAsync("/account/devices/" + phone.DeviceId)));
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(due, await HeldDueAtAsync(await browser.DeleteAsync("/account/devices/" + phone.DeviceId)));
        Assert.Equal(due, await DueAtAsync(await phone.GetAsync(FeedPath)));
        Assert.Null(await DueAtAsync(await other.GetAsync(FeedPath)));
        Assert.Equal(due, await DueAtAsync(await browser.GetAsync("/account/notices")));
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/devices/" + other.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync(FeedPath)).StatusCode);

        var worker = host.Factory.Services.GetRequiredService<RecoveryWorker>();
        host.Clock.Advance(KeyPhoneUnpairs.Wait - TimeSpan.FromMinutes(10));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        // A web session ends within 12 hours: the owner signs in again.
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(FeedPath)).StatusCode);
        Assert.Null(await DueAtAsync(await later.GetAsync("/account/notices")));
        var kinds = await NoticeKindsAsync(later);
        Assert.Single(kinds, k => k == nameof(NoticeKind.PhoneUnpairRequested));
        Assert.Single(kinds, k => k == nameof(NoticeKind.PhoneUnpairDone));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task OnlyThePhoneConcerned_RefusesIt_AndThenItStaysPaired()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        using var other = await SyntheticPhone.SeededAsync(host, userId);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.SendAsync(HttpMethod.Delete, RefusePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Delete, RefusePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, RefusePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.SendAsync(HttpMethod.Delete, RefusePath)).StatusCode);

        host.Clock.Advance(KeyPhoneUnpairs.Wait + TimeSpan.FromHours(1));
        Assert.Equal(0, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
        Assert.Null(await DueAtAsync(await phone.GetAsync(FeedPath)));
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Contains(nameof(NoticeKind.PhoneUnpairRefused), await NoticeKindsAsync(later));
        Assert.DoesNotContain(nameof(NoticeKind.PhoneUnpairDone), await NoticeKindsAsync(later));
    }

    [PostgresFact]
    public async Task ARecoveryAndAHeldUnpairing_NeverWaitTogether_AndTheRecoveryDeviceIsNotUnpairedFromTheWeb()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        await AssertRefusedAsync(await moved.Browser.DeleteAsync("/account/devices/" + recovery.DeviceId), "recovery_pending");
        await AssertRefusedAsync(await moved.Browser.DeleteAsync("/account/devices/" + moved.Phone.DeviceId), "recovery_pending");
        Assert.Equal(HttpStatusCode.OK, (await recovery.GetAsync(FeedPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(FeedPath)).StatusCode);

        // The recovery device withdraws its own request (no block follows); now the phone's unpairing is held.
        Assert.Equal(HttpStatusCode.NoContent, (await recovery.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await moved.Browser.DeleteAsync("/account/devices/" + moved.Phone.DeviceId)).StatusCode);
        await AssertRefusedAsync(await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4), PhoneRecoveries.UnpairPendingReason);

        // Once the phone refused it, the recovery may start again.
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RefusePath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
    }

    [PostgresFact]
    public async Task ARecoveryWhoseDeviceWasUnpairedMeanwhile_IsDropped_AndUnpairsNoOtherPhone()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        // Unpaired by another path than the web (its secret reused, say), which leaves the recovery waiting.
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var unpairing = scope.ServiceProvider.GetRequiredService<DeviceUnpairing>();
            Assert.Equal(
                UnpairOutcome.Unpaired,
                await unpairing.UnpairAsync(moved.UserId, recovery.DeviceId, NoticeKind.DeviceSecretReused, CancellationToken.None));
        }

        host.Clock.Advance(PhoneRecoveries.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.Null((await context.Devices.SingleAsync(d => d.Id == moved.Phone.DeviceId)).RevokedAt);
        Assert.Empty(await context.PhoneRecoveries.ToListAsync());
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryStale));
        Assert.False(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryDone));
    }

    [PostgresFact]
    public async Task ADueUnpairing_WaitsForAPendingReset_WithoutHoldingThePhoneBack_AndFollowsOnceItIsCancelled()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);

        var worker = host.Factory.Services.GetRequiredService<RecoveryWorker>();
        host.Clock.Advance(KeyPhoneUnpairs.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
        Assert.NotNull(await DueAtAsync(await phone.GetAsync(FeedPath)));

        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(FeedPath)).StatusCode);
    }

    [PostgresFact]
    public async Task ThePhoneUnpairingItself_EndsItsHeldUnpairing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);

        Assert.Null(host.Factory.Services.GetRequiredService<ManifestAnchors>().PhoneUnpairOf(userId));
        Assert.Null(await DueAtAsync(await browser.GetAsync("/account/notices")));
        host.Clock.Advance(KeyPhoneUnpairs.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task ThePhoneWithTheKeys_WhoseRowSaysUnpaired_KeepsItsGrant()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await using var context = host.Contexts.For(userId);
        await context.Devices.Where(d => d.Id == phone.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, host.Clock.GetUtcNow()));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        await context.Devices.Where(d => d.Id == phone.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, (DateTimeOffset?)null));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
    }

    [PostgresFact]
    public async Task AHoldWhoseRequestDidNotCommit_GetsItsNoticeFromTheWorker_AndIsNeverReplaced()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        using var other = await SyntheticPhone.SeededAsync(host, userId);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var held = new HeldPhoneUnpair(other.DeviceId, host.Clock.GetUtcNow());
        anchors.RecordPhoneUnpair(userId, held);

        await AssertRefusedAsync(await browser.DeleteAsync("/account/devices/" + phone.DeviceId), UnpairView.UnpairPending);
        Assert.Equal(held, anchors.PhoneUnpairOf(userId));
        var worker = host.Factory.Services.GetRequiredService<RecoveryWorker>();
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Single(await NoticeKindsAsync(browser), k => k == nameof(NoticeKind.PhoneUnpairRequested));
    }

    private static async Task<DateTimeOffset?> HeldDueAtAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("dueAt").GetDateTimeOffset();
        }
    }

    private static async Task<DateTimeOffset?> DueAtAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var due = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("phoneUnpairDueAt");
            return due.ValueKind == JsonValueKind.Null ? null : due.GetDateTimeOffset();
        }
    }
}
