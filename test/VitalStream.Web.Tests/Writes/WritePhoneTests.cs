// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Writes;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>The phone's side: fetching leased writes, reporting them, and verification through the upload.</summary>
[Trait("Db", "Postgres")]
public sealed class WritePhoneTests
{
    [PostgresFact]
    public async Task Phone_FetchesItsWrite_VerifiesTheSignature_AndTheLeaseHoldsFiveMinutes()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        using var other = await SyntheticPhone.PairAsync(host, flows.Browser);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            var older = host.Clock.Now - TimeSpan.FromDays(1);
            await context.Devices.Where(d => d.Id == other.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.CreatedAt, older));
        }

        var (credentialId, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(id)).DeviceId);

        using var foreign = await other.GetAsync("/sync/v1/writes");
        var fetched = Assert.Single(await flows.FetchAsync());
        var again = await flows.FetchAsync();
        host.Clock.Now += WriteLeases.LeaseTime;
        var released = await flows.FetchAsync();

        Assert.Empty((await JsonAsync(foreign)).GetProperty("writes").EnumerateArray());
        Assert.Empty(again);
        Assert.Single(released);
        var qsk = host.Factory.Services.GetRequiredService<InstanceKeys>().QueueSigningPublicKey;
        var item = new WriteItem(
            fetched.GetProperty("id").GetGuid(),
            flows.UserId,
            flows.Phone.DeviceId,
            fetched.GetProperty("credentialId").GetGuid(),
            fetched.GetProperty("operation").GetString()!,
            fetched.GetProperty("type").GetString()!,
            fetched.GetProperty("tier").GetString()!,
            fetched.GetProperty("confirmation").GetString()!,
            WriteItemSigner.PayloadHash(fetched.GetProperty("hpkeEnc").GetBytesFromBase64(), fetched.GetProperty("ciphertext").GetBytesFromBase64()),
            fetched.GetProperty("expiresAtMs").GetInt64());
        Assert.True(WriteItemSigner.Verify(qsk, item, fetched.GetProperty("signature").GetBytesFromBase64()));
        Assert.Equal(credentialId, item.CredentialId);
        Assert.Equal("first_use", item.Confirmation);
    }

    [PostgresFact]
    public async Task AppliedWrite_IsVerifiedOnlyWhenItsSampleComesBack()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (credentialId, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        var sample = Guid.NewGuid();

        using var ack = await flows.AckAsync(id, new { outcome = "applied", sampleUuid = sample });
        var applied = await JsonAsync(await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id));
        await flows.UploadAsync(Guid.NewGuid(), BodyMass, "body", start, start);
        await flows.UploadAsync(sample, BodyMass, "body", start + 1, start + 1);
        var stillOpen = await flows.RowAsync(id);
        await flows.UploadAsync(Guid.NewGuid(), BodyMass, "body", start, start);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Samples.Where(s => s.Uuid == sample).ExecuteDeleteAsync();
        }

        await flows.UploadAsync(sample, BodyMass, "body", start, start);
        var view = await JsonAsync(await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id));

        Assert.Equal(HttpStatusCode.NoContent, ack.StatusCode);
        Assert.Equal("Applied", applied.GetProperty("status").GetString());
        Assert.False(applied.GetProperty("verified").GetBoolean());
        Assert.Null(stillOpen.VerifiedAt);
        Assert.True(view.GetProperty("verified").GetBoolean());
        Assert.Equal(sample, view.GetProperty("sampleUuid").GetGuid());
        await using var check = host.Contexts.For(flows.UserId);
        Assert.Equal(credentialId, await check.Samples.Where(s => s.Uuid == sample).Select(s => s.WriteCredentialId).SingleAsync());
    }

    [PostgresFact]
    public async Task SampleUploadedBeforeTheReport_IsVerifiedByTheReport()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var start = flows.NowUs;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        var sample = Guid.NewGuid();
        await flows.UploadAsync(sample, BodyMass, "body", start, start);

        (await flows.AckAsync(id, new { outcome = "applied", sampleUuid = sample })).EnsureSuccessStatusCode();

        Assert.NotNull((await flows.RowAsync(id)).VerifiedAt);
    }

    [PostgresFact]
    public async Task Reports_AreOnceOnly_FromTheTargetPhone_AndMustFitTheWrite()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        var unfetched = (await JsonAsync(await PostAsync(consumer, Request("u", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        await WriteQueueTests.SetStatusAsync(flows, unfetched, WriteStatus.Pending);
        using var stranger = await SyntheticPhone.PairAsync(host, flows.Browser);

        using var noUuid = await flows.AckAsync(id, new { outcome = "applied" });
        using var noReason = await flows.AckAsync(id, new { outcome = "rejected" });
        using var unknown = await flows.AckAsync(id, new { outcome = "rejected", reason = "whatever" });
        using var foreign = await flows.AckAsync(id, new { outcome = "rejected", reason = "declined" }, stranger);
        using var early = await flows.AckAsync(unfetched, new { outcome = "rejected", reason = "declined" });
        using var declined = await flows.AckAsync(id, new { outcome = "rejected", reason = "declined" });
        using var same = await flows.AckAsync(id, new { outcome = "rejected", reason = "declined" });
        using var changed = await flows.AckAsync(id, new { outcome = "applied", sampleUuid = Guid.NewGuid() });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, noUuid.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, declined.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, same.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        var row = await flows.RowAsync(id);
        Assert.Equal(WriteStatus.Rejected, row.Status);
        Assert.Equal(WriteRejection.Declined, row.Rejection);
    }

    [PostgresFact]
    public async Task ExpiredWrites_AreNeitherHandedOutNorAccepted()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        host.Clock.Now += WritePolicy.Lifetime;

        using var late = await flows.AckAsync(id, new { outcome = "applied", sampleUuid = Guid.NewGuid() });
        var fetched = await flows.FetchAsync();

        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Empty(fetched);
        Assert.Equal(WriteStatus.Expired, (await flows.RowAsync(id)).Status);
    }

    [PostgresFact]
    public async Task UnverifiedAfterADay_TheOwnerIsToldOnce()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (credentialId, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        (await flows.AckAsync(id, new { outcome = "applied", sampleUuid = Guid.NewGuid() })).EnsureSuccessStatusCode();
        var sweeper = host.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<WriteQueueSweeper>().Single();

        await sweeper.SweepOnceAsync(CancellationToken.None);
        host.Clock.Now += WriteQueueSweeper.VerifyWithin;
        await sweeper.SweepOnceAsync(CancellationToken.None);
        await sweeper.SweepOnceAsync(CancellationToken.None);

        await using var context = host.Contexts.For(flows.UserId);
        var notice = Assert.Single(await context.Notices.Where(n => n.Kind == NoticeKind.WriteUnverified).ToListAsync());
        Assert.Equal(credentialId, notice.CredentialId);
    }

    [PostgresFact]
    public async Task FinishedWrites_ArePurgedAfterTheTombstoneLifetime_WaitingOnesAreNot()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var declined = (await JsonAsync(await PostAsync(consumer, Request("d", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        var waiting = (await JsonAsync(await PostAsync(consumer, Request("w", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        (await flows.AckAsync(declined, new { outcome = "rejected", reason = "declined" })).EnsureSuccessStatusCode();
        await WriteQueueTests.SetStatusAsync(flows, waiting, WriteStatus.Pending);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            // Kept pending past its lifetime only to show that waiting rows are never purged.
            await context.WriteQueue.Where(w => w.Id == waiting).ExecuteUpdateAsync(u => u.SetProperty(w => w.ExpiresAt, host.Clock.Now.AddDays(60)));
        }

        var sweeper = host.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<WriteQueueSweeper>().Single();
        host.Clock.Now += WriteQueueSweeper.KeepFor - TimeSpan.FromMinutes(1);
        await sweeper.SweepOnceAsync(CancellationToken.None);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            Assert.Equal(2, await context.WriteQueue.CountAsync());
        }

        host.Clock.Now += TimeSpan.FromMinutes(1);
        await sweeper.SweepOnceAsync(CancellationToken.None);

        await using var check = host.Contexts.For(flows.UserId);
        Assert.Equal([waiting], await check.WriteQueue.Select(w => w.Id).ToListAsync());
    }

    [PostgresFact]
    public async Task PhoneAwaitingReconfirmation_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        using var response = await flows.Phone.GetAsync("/sync/v1/writes");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
