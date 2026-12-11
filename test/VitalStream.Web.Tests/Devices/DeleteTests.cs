// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class DeleteTests
{
    [PostgresFact]
    public async Task Device_DeletesOnlyItsOwnUploads_UpToItsCap_AndTheRestWaitForTheOwner()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, phone) = await PairedWithPassphraseAsync(host);
        using var other = await SyntheticPhone.PairAsync(host, browser);
        var uuids = await UploadManyAsync(host, userId, phone, 100);

        var foreign = await DeleteAsync(other, uuids[..3]);
        var first = await DeleteAsync(phone, uuids[..25]);
        var repeat = await DeleteAsync(phone, uuids[..25]);

        Assert.Equal((0, 0, 3), foreign);
        Assert.Equal((20, 5, 0), first); // 2 % of 100 uploads is below the floor of 20
        Assert.Equal((0, 0, 25), repeat);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeletesPending"));
        var pendingPath = $"/account/devices/{phone.DeviceId}/pending-deletes";
        var pending = await (await browser.GetAsync(pendingPath)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, pending.GetProperty("pending").GetInt32());
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync(pendingPath + "/confirm")).StatusCode);
        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        Assert.Equal(5, (await browser.PostForJsonAsync(pendingPath + "/confirm")).GetProperty("deleted").GetInt32());
        Assert.Equal(25, await DeletedCountAsync(host, userId));

        Assert.Equal((0, 2, 0), await DeleteAsync(phone, uuids[25..27]));
        Assert.Equal(HttpStatusCode.OK, (await browser.DeleteAsync(pendingPath)).StatusCode);
        Assert.Equal(25, await DeletedCountAsync(host, userId));
        Assert.DoesNotContain("ManyDeletes", await NoticeKindsAsync(browser));
    }

    [PostgresFact]
    public async Task DeletingASeries_DeletesItsChunksToo_CountsOnceAgainstTheCap_AndTheOwnerRestoresAllOfIt()
    {
        const string Heartbeat = "HKDataTypeIdentifierHeartbeatSeries";
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var plain = await UploadManyAsync(host, userId, phone, 40);
        var summary = Guid.NewGuid();
        var chunks = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        var anotherSeries = await UploadSeriesAsync(host, userId, phone, Guid.NewGuid(), [], (9_000_000, 9_000_900));
        await UploadSeriesAsync(host, userId, phone, summary, chunks, (1_000_000, 1_600_000));
        var since = host.Clock.GetUtcNow();

        var first = await DeleteAsync(phone, [summary]);

        Assert.Equal((1, 0, 0), first);
        Assert.Equal(6, await DeletedCountAsync(host, userId));

        // 46 uploads: the cap is the floor of 20. The series cost one of them, so 19 more go and the 20th waits.
        Assert.Equal((19, 1, 0), await DeleteAsync(phone, [.. plain.Take(19), anotherSeries]));
        Assert.Equal(6 + 19, await DeletedCountAsync(host, userId));

        var restored = (await browser.PostForJsonAsync($"/account/devices/{phone.DeviceId}/restore", new { since })).GetProperty("restored").GetInt32();
        Assert.Equal(25, restored);
        Assert.Equal(0, await DeletedCountAsync(host, userId));
        Assert.Equal(Heartbeat, await TypeOfAsync(host, userId, summary));
    }

    [PostgresFact]
    public async Task ManyDeletesInADay_RaiseOneNoticePerDevice()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var uuids = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            uuids.AddRange(await UploadManyAsync(host, userId, phone, 500));
        }

        Assert.Equal((DeviceDeletes.DigestThreshold, 0, 0), await DeleteAsync(phone, [.. uuids.Take(DeviceDeletes.DigestThreshold)]));
        Assert.DoesNotContain("ManyDeletes", await NoticeKindsAsync(browser));
        Assert.Equal((5, 0, 0), await DeleteAsync(phone, [.. uuids.Skip(50).Take(5)]));
        Assert.Equal((5, 0, 0), await DeleteAsync(phone, [.. uuids.Skip(55).Take(5)]));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "ManyDeletes"));
    }

    [PostgresFact]
    public async Task Owner_RestoresADevicesDeletesWithinSevenDays_OrDiscardsItsUploads_AndOldTombstonesArePurged()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, phone) = await PairedWithPassphraseAsync(host);
        var since = host.Clock.GetUtcNow();
        var uuids = await UploadManyAsync(host, userId, phone, 100);
        await DeleteAsync(phone, uuids[..2]);
        var seqBefore = await MaxChangeSeqAsync(host, userId);

        var restorePath = $"/account/devices/{phone.DeviceId}/restore";
        Assert.Equal(2, (await browser.PostForJsonAsync(restorePath, new { since })).GetProperty("restored").GetInt32());
        Assert.Equal(0, await DeletedCountAsync(host, userId));
        Assert.True(await MaxChangeSeqAsync(host, userId) > seqBefore);

        await DeleteAsync(phone, uuids[..2]);
        host.Clock.Advance(DeviceDeletes.UndoWindow + TimeSpan.FromMinutes(1));
        using var later = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, later, passphrase);
        Assert.Equal(0, (await later.PostForJsonAsync(restorePath, new { since })).GetProperty("restored").GetInt32());
        await PurgeAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(2, await context.Samples.CountAsync(s => s.DeletedAt != null && s.Ciphertext == null && s.Nonce == null));
            Assert.Equal(98, await context.Samples.CountAsync(s => s.Ciphertext != null));
        }

        var discarded = await later.PostForJsonAsync($"/account/devices/{phone.DeviceId}/discard", new { since });
        Assert.Equal(98, discarded.GetProperty("discarded").GetInt32());
        host.Clock.Advance(DeletedSamplePurge.TombstoneLifetime);
        await PurgeAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(0, await context.Samples.CountAsync());
        }
    }

    private static async Task<Guid> UploadSeriesAsync(
        IdentityHost host, Guid userId, SyntheticPhone phone, Guid summary, IReadOnlyList<Guid> chunks, (long StartUs, long EndUs) span)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, [summary, .. chunks], group: "vitals", type: "HKDataTypeIdentifierHeartbeatSeries", span: span);
        using var owned = dataKey;
        await UploadAsync(phone, batch);
        return summary;
    }

    private static async Task<string> TypeOfAsync(IdentityHost host, Guid userId, Guid uuid)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Samples.Where(s => s.Uuid == uuid).Select(s => s.Type).SingleAsync();
    }

    private static async Task<Guid[]> UploadManyAsync(IdentityHost host, Guid userId, SyntheticPhone phone, int count)
    {
        var uuids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids);
        using var owned = dataKey;
        await UploadAsync(phone, batch);
        return uuids;
    }

    private static async Task<(int Deleted, int Pending, int Ignored)> DeleteAsync(SyntheticPhone phone, Guid[] uuids)
    {
        using var response = await phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("deleted").GetInt32(), body.GetProperty("pending").GetInt32(), body.GetProperty("ignored").GetInt32());
    }

    private static async Task<int> DeletedCountAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Samples.CountAsync(s => s.DeletedAt != null);
    }

    private static async Task<long> MaxChangeSeqAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Samples.MaxAsync(s => s.ChangeSeq);
    }

    private static Task PurgeAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<DeletedSamplePurge>().Single().PurgeOnceAsync(CancellationToken.None);
}
