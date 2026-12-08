// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A recovery proves the code with a MAC, never the code; it waits 24 hours, through a freeze; the pinned phone cancels it
/// (and blocks new ones for a week); the owner cancels it or removes the device on the web. A new code comes only with a new
/// kit; one without the code waits, and the old code (even within the phone's block) or a freeze stops it.
/// </summary>
public sealed class PhoneRecoveryRequestTests
{
    [PostgresFact]
    public async Task ARecoveryProvingTheCode_WaitsADay_ThenTakesOverAndUnpairsTheOldPhone_AndTheCodeIsNeverStored()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.OK, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);
        var wrong = Change4(host, moved, recovery.DeviceId, new byte[20]);
        await AssertRefusedAsync(await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: wrong), "code");
        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, RecoveryPath, body: wrong), "not_recovery_device");

        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await recovery.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var stored = (await context.PhoneRecoveries.SingleAsync()).Request;
            Assert.DoesNotContain(Convert.ToBase64String(moved.Change2.RecoveryCode), System.Text.Encoding.UTF8.GetString(stored), StringComparison.Ordinal);
        }

        var worker = host.Factory.Services.GetRequiredService<RecoveryWorker>();
        host.Clock.Advance(PhoneRecoveries.Wait - TimeSpan.FromMinutes(1));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
        using (var listed = await recovery.GetAsync(GrantsPath))
        {
            Assert.Equal(2, (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength());
        }

        await using var after = host.Contexts.For(moved.UserId);
        Assert.True(await after.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch + 1));
        Assert.Empty(await after.PhoneRecoveries.ToListAsync());
        var kinds = await after.Notices.Select(n => n.Kind).ToListAsync();
        Assert.Contains(NoticeKind.RecoveryRequested, kinds);
        Assert.Contains(NoticeKind.RecoveryDone, kinds);
        Assert.NotNull((await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId)).PausedAt);
    }

    [PostgresFact]
    public async Task TheOwnerCancelsOnTheWeb_ThePhoneCancelsAndBlocksAWeek_AndCanRemoveTheRecoveryDevice()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Browser.DeleteAsync("/account/recovery")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        await AssertRefusedAsync(await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4), "blocked");
        Assert.Equal(HttpStatusCode.NotFound, (await recovery.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await moved.Browser.DeleteAsync("/account/recovery-device")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await recovery.GetAsync(RecoveryPath)).StatusCode);
    }

    [PostgresFact]
    public async Task TheWebCancelsOneRecovery_ThenOnlyThePhoneCanStopTheNext_UntilThePhoneActs()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Browser.DeleteAsync("/account/recovery")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Browser.DeleteAsync("/account/recovery")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Browser.DeleteAsync("/account/recovery-device")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);

        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.RecoveryCancelledOnWeb));
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryCancelled));
    }

    [PostgresFact]
    public async Task ANewCodeOnlyComesWithANewKit_AndTheOldCodeStillStopsAWaitingOne_EvenWithinThePhonesBlock()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.NotFound, (await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/recovery/code", body: NewRecovery(moved.UserId))).StatusCode);

        // The phone cancels a recovery (no recovery for a week), then asks for a new kit without the code.
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        await AssertRefusedAsync(await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4), "blocked");
        var kit = JsonSerializer.SerializeToElement(Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode), JsonSerializerOptions.Web);
        var withoutProof = new { manifest = kit.GetProperty("manifest"), seals = kit.GetProperty("seals"), recovery = kit.GetProperty("recovery") };
        Assert.Equal(HttpStatusCode.Accepted, (await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest/kit", body: withoutProof)).StatusCode);

        // The owner's old code still starts a recovery, which cancels the waiting kit.
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moved.Phone.GetAsync("/sync/v1/phone-manifest/kit")).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.KitRenewalCancelled));
        Assert.Empty(await context.PhoneKitRenewals.ToListAsync());
    }

    [PostgresFact]
    public async Task AFreezeOnTheWeb_StopsAWaitingNewKitBeingCarriedOut()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var kit = JsonSerializer.SerializeToElement(Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode), JsonSerializerOptions.Web);
        var withoutProof = new { manifest = kit.GetProperty("manifest"), seals = kit.GetProperty("seals"), recovery = kit.GetProperty("recovery") };
        Assert.Equal(HttpStatusCode.Accepted, (await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest/kit", body: withoutProof)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);

        host.Clock.Advance(PendingKitRenewals.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));
        await using var context = host.Contexts.For(moved.UserId);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.KitRenewalStale));
        Assert.True(await context.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch));
        Assert.False(await context.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == moved.Change2.Manifest.KeyEpoch + 1));
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
    }

    [PostgresFact]
    public async Task ARecoveryOverTakenByTheOldPhone_IsDroppedWithANotice()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await ListAsync(host, moved);
        host.Clock.Advance(PhoneRecoveries.Wait);
        Assert.Equal(0, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));

        await using var context = host.Contexts.For(moved.UserId);
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryStale));
        Assert.Empty(await context.PhoneRecoveries.ToListAsync());
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
    }
}
