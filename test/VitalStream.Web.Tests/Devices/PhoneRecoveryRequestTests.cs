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

/// <summary>A recovery that proves the code waits 24 hours, through a freeze; the old phone can cancel it; then it takes over.</summary>
public sealed class PhoneRecoveryRequestTests
{
    [PostgresFact]
    public async Task ARecoveryProvingTheCode_WaitsADay_CanBeCancelledByTheOldPhone_ThenTakesOverAndUnpairsIt()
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
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        var worker = host.Factory.Services.GetRequiredService<RecoveryWorker>();
        host.Clock.Advance(PhoneRecoveries.Wait - TimeSpan.FromMinutes(1));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
        using (var listed = await recovery.GetAsync(GrantsPath))
        {
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            Assert.Equal(2, (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength());
        }

        await using var context = host.Contexts.For(moved.UserId);
        Assert.True(await context.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch + 1));
        Assert.Empty(await context.PhoneRecoveries.ToListAsync());
        var kinds = await context.Notices.Select(n => n.Kind).ToListAsync();
        Assert.Contains(NoticeKind.RecoveryRequested, kinds);
        Assert.Contains(NoticeKind.RecoveryCancelled, kinds);
        Assert.Contains(NoticeKind.RecoveryDone, kinds);
        Assert.NotNull((await CredentialFlows.RowAsync(host, moved.UserId, moved.ReaderId)).PausedAt);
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
