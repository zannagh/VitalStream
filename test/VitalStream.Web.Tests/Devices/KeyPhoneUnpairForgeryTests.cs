// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Someone who can write the database (and has the passkey) cannot unpair the phone that holds the keys at once from the
/// web: with nothing vouched for, every device counts as that phone, its row there or not.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyPhoneUnpairForgeryTests
{
    private const string FeedPath = "/sync/v1/notices";

    [PostgresFact]
    public async Task WithAPinNothingVouchesFor_AnyPhoneIsHeld()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PhoneSetupFlows.PairedAsync(host);
        using var other = await SyntheticPhone.SeededAsync(host, userId);
        await using var context = host.Contexts.For(userId);
        await CorruptPinAsync(context);

        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + other.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(FeedPath)).StatusCode);
    }

    [PostgresFact]
    public async Task ManifestsAndPinClearedInTheDatabase_StillHoldThePhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await using var context = host.Contexts.For(userId);
        await context.PhoneManifests.ExecuteDeleteAsync();
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, (byte[]?)null));

        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
    }

    [PostgresFact]
    public async Task ThePhonesRowDeletedBehindAPinNothingVouchesFor_KeepsItsGrant()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await using var context = host.Contexts.For(userId);
        await CorruptPinAsync(context);
        var row = await context.Devices.AsNoTracking().SingleAsync(d => d.Id == phone.DeviceId);
        await context.Notices.Where(n => n.DeviceId == phone.DeviceId).ExecuteDeleteAsync();
        await context.UploadDays.Where(d => d.DeviceId == phone.DeviceId).ExecuteDeleteAsync();
        await context.UploadBatches.Where(b => b.DeviceId == phone.DeviceId).ExecuteDeleteAsync();
        await context.WriteQueue.Where(w => w.DeviceId == phone.DeviceId).ExecuteDeleteAsync();
        await context.PendingDeletes.Where(p => p.DeviceId == phone.DeviceId).ExecuteDeleteAsync();
        await context.Devices.Where(d => d.Id == phone.DeviceId).ExecuteDeleteAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        context.Devices.Add(row);
        await context.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(FeedPath)).StatusCode);
    }

    [PostgresFact]
    public async Task AResetDateWrittenIntoTheDatabase_DoesNotDeferADueUnpairing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);
        await using var context = host.Contexts.For(userId);
        var forged = host.Clock.GetUtcNow() + TimeSpan.FromDays(30);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ResetDueAt, forged));

        host.Clock.Advance(KeyPhoneUnpairs.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(FeedPath)).StatusCode);
    }

    // One byte of the stored pin changed: the anchor vouches for it no more.
    private static async Task CorruptPinAsync(VitalStream.Core.Data.VitalStreamDbContext context)
    {
        var pin = (await context.Users.Select(u => u.PhonePin).SingleAsync())!;
        pin[^1] ^= 0x01;
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, pin));
    }
}
