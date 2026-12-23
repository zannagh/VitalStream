// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Tests;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneHandoffTests;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A recovery device that became the account's phone, by a recovery or a handoff, uploads and takes writes like any phone,
/// also after a recovery device's week. One that still waits, or was cancelled, does neither, whatever a database writer
/// changes.
/// </summary>
public sealed class RecoveredPhoneSyncTests
{
    private const string WritesPath = "/sync/v1/writes";

    [PostgresFact]
    public async Task ARecoveredPhone_UploadsAndTakesWrites_AlsoAfterTheRecoveryDevicesWeek()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        var manifest = ManifestOf(change4);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);
        await AssertDoesNotSyncAsync(moved, recovery, manifest);

        host.Clock.Advance(PhoneRecoveries.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(1, await RunWorkerAsync(host));
        await AssertSyncsForGoodAsync(host, moved, recovery, manifest);
    }

    [PostgresFact]
    public async Task APhoneThatTookTheKeysOver_UploadsAndTakesWrites_AlsoAfterTheRecoveryDevicesWeek()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: newPhone.DeviceId);
        var manifest = PhoneManifestVerifier.ReadUnchecked(change).Manifest;
        var handoffId = Guid.NewGuid();
        var handoff = Handoff(host, moved, handoffId, newPhone.DeviceId, manifest.Phones[0].UploadPublicKey);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: handoff)).StatusCode);

        // Handed the keys, but not the phone yet.
        await AssertDoesNotSyncAsync(moved, newPhone, manifest);

        Assert.Equal(HttpStatusCode.OK, (await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId))).StatusCode);
        await AssertSyncsForGoodAsync(host, moved, newPhone, manifest);
    }

    [PostgresFact]
    public async Task ADatabaseWriter_CannotMakeAWaitingRecoveryDeviceThePhone_NorACancelledOne()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        var manifest = ManifestOf(change4);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        // The wait is over as the row says it, and the old phone is gone from the database.
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var past = host.Clock.Now - PhoneRecoveries.Wait - TimeSpan.FromHours(1);
            await context.PhoneRecoveries.ExecuteUpdateAsync(u => u.SetProperty(r => r.RequestedAt, past));
            await context.Devices.Where(d => d.Id == moved.Phone.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, past));
        }

        Assert.Equal(0, await RunWorkerAsync(host));
        await AssertDoesNotSyncAsync(moved, recovery, manifest);

        // Cancelled, then the row is written back and the wait goes by: the anchor holds no recovery.
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var row = await context.PhoneRecoveries.AsNoTracking().SingleAsync();
            Assert.Equal(HttpStatusCode.NoContent, (await recovery.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
            context.PhoneRecoveries.Add(row);
            await context.SaveChangesAsync();
        }

        host.Clock.Advance(PhoneRecoveries.Wait + TimeSpan.FromMinutes(1));
        Assert.Equal(0, await RunWorkerAsync(host));
        await AssertDoesNotSyncAsync(moved, recovery, manifest);
    }

    private static async Task AssertSyncsForGoodAsync(IdentityHost host, MovedWithClients moved, SyntheticPhone phone, PhoneManifest manifest)
    {
        Assert.False(host.Factory.Services.GetRequiredService<DeviceGrants>().IsRecovery(phone.DeviceId, moved.UserId));
        Assert.Equal(HttpStatusCode.OK, await UploadAsync(moved, phone, manifest));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(WritesPath)).StatusCode);

        host.Clock.Advance(RecoveryDevicePolicy.Lifetime + TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.OK, await UploadAsync(moved, phone, manifest));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync(WritesPath)).StatusCode);
    }

    private static async Task AssertDoesNotSyncAsync(MovedWithClients moved, SyntheticPhone phone, PhoneManifest manifest)
    {
        Assert.Equal(HttpStatusCode.Forbidden, await UploadAsync(moved, phone, manifest));
        Assert.Equal(HttpStatusCode.Forbidden, await UploadAsync(moved, phone, moved.Change2.Manifest));
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.GetAsync(WritesPath)).StatusCode);
    }

    private static async Task<HttpStatusCode> UploadAsync(MovedWithClients moved, SyntheticPhone phone, PhoneManifest manifest)
    {
        var activity = manifest.Groups.Single(g => g.Group == "activity");
        var (batch, dataKey) = SyntheticBatch.SealTo(
            moved.UserId, (int)manifest.KeyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, [Guid.NewGuid()]);
        using (dataKey)
        {
            using var response = await UploadTests.PostAsync(phone, batch);
            return response.StatusCode;
        }
    }

    private static Task<int> RunWorkerAsync(IdentityHost host) =>
        host.Factory.Services.GetRequiredService<RecoveryWorker>().RunOnceAsync(CancellationToken.None);

    private static PhoneManifest ManifestOf(object change) =>
        PhoneManifestVerifier.ReadUnchecked(
            JsonSerializer.SerializeToElement(change, JsonSerializerOptions.Web).GetProperty("manifest").GetBytesFromBase64()).Manifest;
}
