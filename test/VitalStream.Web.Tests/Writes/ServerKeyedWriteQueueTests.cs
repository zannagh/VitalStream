// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;
using static VitalStream.Web.Tests.Writes.WriteQueueTests;

namespace VitalStream.Web.Tests.Writes;

/// <summary>Queued writes on an account whose server holds the keys: restricted types, no phone paired, and several phones. They go with the server-keyed core.</summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWriteQueueTests
{
    [PostgresFact]
    public async Task AfterAnAppliedWrite_TheSameTypeIsAutomatic_ButRestrictedTypesAlwaysNeedConfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body", Glucose], consent: [Glucose]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;
        var first = (await JsonAsync(await PostAsync(consumer, Request("a", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        var sugar = (await JsonAsync(await PostAsync(consumer, Request("g1", Glucose, start, 100, "mg/dL")))).GetProperty("id").GetGuid();
        await SetStatusAsync(flows, first, WriteStatus.Applied);
        await SetStatusAsync(flows, sugar, WriteStatus.Applied);

        var second = await flows.RowAsync((await JsonAsync(await PostAsync(consumer, Request("b", BodyMass, start, 71, "kg")))).GetProperty("id").GetGuid());
        var sugarAgain = await flows.RowAsync((await JsonAsync(await PostAsync(consumer, Request("g2", Glucose, start, 101, "mg/dL")))).GetProperty("id").GetGuid());

        Assert.Equal(ConfirmationMode.Auto, second.Confirmation);
        Assert.Equal(WriteTier.Restricted, sugarAgain.Tier);
        Assert.Equal(ConfirmationMode.Every, sugarAgain.Confirmation);
        Assert.True(Signing(host).Verify(sugarAgain));
    }

    [PostgresFact]
    public async Task WithoutAnActivePhone_NothingIsQueued()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host, pairPhone: false);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;

        using var response = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [PostgresFact]
    public async Task WritesGoToTheNewestActivePhone_NeverToOneWaitingForReconfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await Devices.SyntheticPhone.PairAsync(host, flows.Browser);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var toNewer = (await JsonAsync(await PostAsync(consumer, Request("1", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.Where(d => d.Id == newer.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        var toOlder = (await JsonAsync(await PostAsync(consumer, Request("2", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        Assert.Equal(newer.DeviceId, (await flows.RowAsync(toNewer)).DeviceId);
        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(toOlder)).DeviceId);
    }

    [PostgresFact]
    public async Task PendingWrites_AreCappedPerCredential_RestrictedOnesTighter()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body", Glucose], consent: [Glucose]);
        var (_, other) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using var second = other;
        for (var i = 0; i < WritePolicy.MaxPendingRestricted; i++)
        {
            using var accepted = await PostAsync(consumer, Request("g" + i, Glucose, flows.NowUs, 100, "mg/dL"));
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        }

        using var sixth = await PostAsync(consumer, Request("g-over", Glucose, flows.NowUs, 100, "mg/dL"));
        using var standard = await PostAsync(consumer, Request("s", BodyMass, flows.NowUs, 70, "kg"));
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, standard.StatusCode);

        await using (var context = host.Contexts.For(flows.UserId))
        {
            var template = await context.WriteQueue.AsNoTracking().FirstAsync(w => w.Type == BodyMass);
            context.WriteQueue.AddRange(Enumerable.Range(0, WritePolicy.MaxPending - WritePolicy.MaxPendingRestricted - 1).Select(i => Copy(template, "p" + i)));
            await context.SaveChangesAsync();
        }

        using var full = await PostAsync(consumer, Request("full", BodyMass, flows.NowUs, 70, "kg"));
        using var others = await PostAsync(other, Request("o", BodyMass, flows.NowUs, 70, "kg"));
        Assert.Equal(HttpStatusCode.TooManyRequests, full.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, others.StatusCode);
    }
}
