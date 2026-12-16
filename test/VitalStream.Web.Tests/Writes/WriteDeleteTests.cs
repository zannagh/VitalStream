// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary><c>DELETE /api/v1/samples/{uuid}</c>: only of samples the same credential wrote, through the phone that holds them.</summary>
[Trait("Db", "Postgres")]
public sealed class WriteDeleteTests
{
    [PostgresFact]
    public async Task Credential_DeletesWhatItWrote_ThroughThePhoneThatUploadedIt_AndTheTombstoneVerifiesIt()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (credentialId, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var sample = Guid.NewGuid();
        await flows.WrittenAsync(consumer, sample);

        using var queued = await DeleteAsync(consumer, sample);
        using var repeated = await DeleteAsync(consumer, sample);

        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var id = (await JsonAsync(queued)).GetProperty("id").GetGuid();
        var row = await flows.RowAsync(id);
        Assert.Equal(WriteOperation.Delete, row.Operation);
        Assert.Equal(sample, row.TargetSampleUuid);
        Assert.Equal(flows.Phone.DeviceId, row.DeviceId);
        Assert.Equal(ConfirmationMode.FirstUse, row.Confirmation);
        Assert.True(WriteQueueTests.Signing(host).Verify(row));
        var payload = flows.Open(row);
        Assert.Equal("delete", payload.GetProperty("op").GetString());
        Assert.Equal(sample, payload.GetProperty("sampleUuid").GetGuid());
        Assert.Equal(credentialId, payload.GetProperty("credentialId").GetGuid());

        Assert.Contains(await flows.FetchAsync(), w => w.GetProperty("id").GetGuid() == id);
        (await flows.AckAsync(id, new { outcome = "applied" })).EnsureSuccessStatusCode();
        Assert.Null((await flows.RowAsync(id)).VerifiedAt);
        (await flows.Phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids = new[] { sample } })).EnsureSuccessStatusCode();
        Assert.NotNull((await flows.RowAsync(id)).VerifiedAt);
    }

    [PostgresFact]
    public async Task SamplesWrittenByAnotherCredential_OrUploadedByThePhone_CannotBeDeleted()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, writer) = await flows.ConsumerAsync(["body"]);
        var (_, other) = await flows.ConsumerAsync(["body"]);
        using var a = writer;
        using var b = other;
        var written = Guid.NewGuid();
        await flows.WrittenAsync(writer, written);
        var own = Guid.NewGuid();
        await flows.UploadAsync(own, BodyMass, "body", flows.NowUs, flows.NowUs);

        using var byOther = await DeleteAsync(other, written);
        using var phones = await DeleteAsync(writer, own);
        using var unknown = await DeleteAsync(writer, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, byOther.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, phones.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [PostgresFact]
    public async Task ReportedButUnverifiedWrites_AndForeignSamplesReportedAsWritten_GiveNoDeleteRight()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var earlier = Guid.NewGuid();
        await flows.UploadAsync(earlier, BodyMass, "body", flows.NowUs - 60_000_000, flows.NowUs - 60_000_000);
        host.Clock.Now += TimeSpan.FromSeconds(1);
        var start = flows.NowUs - 60_000_000;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();

        // The phone claims a sample it uploaded before the write existed.
        (await flows.AckAsync(id, new { outcome = "applied", sampleUuid = earlier })).EnsureSuccessStatusCode();
        using var response = await DeleteAsync(consumer, earlier);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null((await flows.RowAsync(id)).VerifiedAt);
        await using var context = host.Contexts.For(flows.UserId);
        Assert.Null(await context.Samples.Where(s => s.Uuid == earlier).Select(s => s.WriteCredentialId).SingleAsync());
    }

    [PostgresFact]
    public async Task DeleteNeedsAWriteScopeForTheType_AndAWellFormedKey()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var sample = Guid.NewGuid();
        await flows.WrittenAsync(consumer, sample);

        using var badKey = await consumer.SendAsync(HttpMethod.Delete, "/api/v1/samples/" + sample, r => r.Headers.Add("Idempotency-Key", "not a key"));

        // A reader that signs with a key of its own still holds no write scope: the bare scope refusal, not a signature's.
        var (readerId, readOnly) = await flows.ReaderAsync("body");
        readOnly.Dispose();
        using var reader = new SyntheticConsumer(host, readOnly.Credential) { Writer = new WriteSigner(host, flows.UserId, readerId, SigningKeys.Create()) };
        using var unscoped = await DeleteAsync(reader, sample);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, badKey.StatusCode);
        Assert.Equal("The idempotency key is malformed.", (await JsonAsync(badKey)).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, unscoped.StatusCode);
        Assert.Empty(await unscoped.Content.ReadAsStringAsync());
    }
}
