// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>The phone's side: fetching leased writes, reporting them, and verification through the upload.</summary>
[Trait("Db", "Postgres")]
public sealed class WritePhoneTests
{
    [PostgresFact]
    public async Task SampleUploadedBeforeTheReport_IsVerifiedByTheReport()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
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
    public async Task ExpiredWrites_AreNeitherHandedOutNorAccepted()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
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
        await using var flows = await PhoneKeyedAsync(host);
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
        await using var flows = await PhoneKeyedAsync(host);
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
        await using var flows = await PhoneKeyedAsync(host);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        using var response = await flows.Phone.GetAsync("/sync/v1/writes");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
