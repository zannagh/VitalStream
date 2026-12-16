// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// Writes on an account whose server holds the keys and pairs more than one phone, or whose client reads its own writes'
/// status: what a phone-keyed account cannot have. They go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWritePhoneTests
{
    [PostgresFact]
    public async Task AnotherPhoneOfTheAccount_NeitherFetchesNorReportsAWriteMeantForTheFirst()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        using var other = await SyntheticPhone.SeededAsync(host, flows.UserId);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            var older = host.Clock.Now - TimeSpan.FromDays(1);
            await context.Devices.Where(d => d.Id == other.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.CreatedAt, older));
        }

        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(id)).DeviceId);

        using var foreignFetch = await other.GetAsync("/sync/v1/writes");
        Assert.Single(await flows.FetchAsync());
        using var foreignReport = await flows.AckAsync(id, new { outcome = "rejected", reason = "declined" }, other);

        Assert.Empty((await JsonAsync(foreignFetch)).GetProperty("writes").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, foreignReport.StatusCode);
    }

    [PostgresFact]
    public async Task TheCreatorsStatusView_TellsAppliedAndThenVerified()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var start = flows.NowUs - 60_000_000;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, start, 70, "kg")))).GetProperty("id").GetGuid();
        await flows.FetchAsync();
        var sample = Guid.NewGuid();

        (await flows.AckAsync(id, new { outcome = "applied", sampleUuid = sample })).EnsureSuccessStatusCode();
        var applied = await JsonAsync(await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id));
        await flows.UploadAsync(sample, BodyMass, "body", start, start);
        var view = await JsonAsync(await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id));

        Assert.Equal("Applied", applied.GetProperty("status").GetString());
        Assert.False(applied.GetProperty("verified").GetBoolean());
        Assert.True(view.GetProperty("verified").GetBoolean());
        Assert.Equal(sample, view.GetProperty("sampleUuid").GetGuid());
    }

    [PostgresFact]
    public async Task TheStatusView_LeavesNoTraceOfTheValueOrTheKey()
    {
        const string key = "canary-7f3e9b1d";
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request(key, BodyMass, flows.NowUs, 61.2345678, "kg")))).GetProperty("id").GetGuid();

        using var status = await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id);
        var view = await status.Content.ReadAsStringAsync();
        await host.Factory.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Contains(id.ToString(), view, StringComparison.OrdinalIgnoreCase);
        foreach (var marker in new[] { "61.234", key })
        {
            Assert.DoesNotContain(marker, view, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(marker, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(marker, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
        }
    }
}
