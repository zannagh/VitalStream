// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Payload;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class UploadTests
{
    [PostgresFact]
    public async Task Batch_IsStoredUnopened_ARetryReplays_AndOtherContentUnderItsIdIsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var uuids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids);
        using var owned = dataKey;

        var first = await UploadAsync(phone, batch);
        var retry = await UploadAsync(phone, batch);
        var changed = SyntheticBatch.Hashed(batch with { Samples = [batch.Samples[0]] });

        Assert.Equal(2, first.GetProperty("accepted").GetInt32());
        Assert.Equal(first.ToString(), retry.ToString());
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(phone, changed)).StatusCode);
        await using var context = host.Contexts.For(userId);
        var stored = await context.Samples.AsNoTracking().OrderBy(s => s.StartUs).ToListAsync();
        Assert.Equal(uuids, stored.Select(s => s.Uuid));
        Assert.All(stored, s => Assert.Equal(phone.DeviceId, s.UploadedByDevice));
        Assert.Equal(2, stored.Select(s => s.ChangeSeq).Where(seq => seq > 0).Distinct().Count());
        var aad = new SampleAad(userId, uuids[1], SyntheticBatch.StepType, stored[1].StartUs, stored[1].EndUs, stored[1].SourceId, 1);
        Assert.Equal("synthetic1", Encoding.UTF8.GetString(SamplePayloadCipher.Open(dataKey, aad, [.. stored[1].Nonce!, .. stored[1].Ciphertext!])));
        Assert.Equal(1, await context.DataKeys.CountAsync());
    }

    [PostgresFact]
    public async Task KnownUuids_AreRefusedAndListed_TheRestIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var known = Guid.NewGuid();
        var (first, firstKey) = await SyntheticBatch.SealAsync(host, userId, [known]);
        var (second, secondKey) = await SyntheticBatch.SealAsync(host, userId, [known, Guid.NewGuid()]);
        using var owned = firstKey;
        using var alsoOwned = secondKey;
        await UploadAsync(phone, first);

        var answer = await UploadAsync(phone, second);

        Assert.Equal(1, answer.GetProperty("accepted").GetInt32());
        Assert.Equal(known, Assert.Single(answer.GetProperty("rejected").EnumerateArray()).GetGuid());
    }

    [PostgresFact]
    public async Task Batch_WithATypeOfAnotherGroup_ABadHashOrStaleEpochs_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;
        var foreignType = batch.Samples[0] with { Type = "HKQuantityTypeIdentifierHeartRate" };

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(phone, SyntheticBatch.Hashed(batch with { Samples = [foreignType] }))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(phone, SyntheticBatch.Hashed(batch with { Group = "vitals" }))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(phone, batch with { ContentHash = new byte[32] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(phone, SyntheticBatch.Hashed(batch with { GroupEpoch = 2 }))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(phone, SyntheticBatch.Hashed(batch with { KeyEpoch = 2 }))).StatusCode);
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.Samples.CountAsync());
    }

    [PostgresFact]
    public async Task DeviceWaitingForConfirmation_CannotUpload()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(phone, batch)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
    }

    [PostgresFact]
    public async Task RolledBackManifest_IsNotVouchedFor_AndUploadsAgainstItAreRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        byte[] current;
        await using (var context = host.Contexts.For(userId))
        {
            current = (await context.Users.SingleAsync()).Manifest!;
        }

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/activity/rotate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);

        // A database writer puts back the manifest and group keys from before the rotation.
        await using (var context = host.Contexts.For(userId))
        {
            await context.GroupKeys.Where(g => g.GroupEpoch == 2).ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, current));
        }

        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(phone, batch)).StatusCode);
        Assert.True(File.Exists(host.AnchorFile));
    }

    internal static async Task<HttpResponseMessage> PostAsync(SyntheticPhone phone, BatchUpload batch) =>
        await phone.SendAsync(HttpMethod.Post, "/sync/v1/batches", body: batch);

    internal static async Task<JsonElement> UploadAsync(SyntheticPhone phone, BatchUpload batch)
    {
        using var response = await PostAsync(phone, batch);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
