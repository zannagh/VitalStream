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
/// Which phone a write of an account made by phone setup goes to when the account holds more than one device row with a
/// stored key: the newest active one, never one waiting for reconfirmation or unpaired and revived in the database; and
/// another phone of the account neither fetches nor reports it. A write client never reads the write status.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneKeyedWriteRoutingTests
{
    [PostgresFact]
    public async Task WritesGoToTheNewestActivePhone_NeverToOneWaitingForReconfirmation()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await SyntheticPhone.SeededAsync(host, flows.UserId);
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
    public async Task UnpairedPhoneRevivedInTheDatabase_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await SyntheticPhone.SeededAsync(host, flows.UserId);
        Assert.Equal(HttpStatusCode.NoContent, (await newer.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.Where(d => d.Id == newer.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, (DateTimeOffset?)null));
        }

        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(id)).DeviceId);
    }

    [PostgresFact]
    public async Task AnotherPhoneOfTheAccount_NeitherFetchesNorReportsAWriteMeantForTheFirst()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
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
    public async Task WriteClient_CannotReadTheWriteStatus()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        using var status = await consumer.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id);

        Assert.Equal(HttpStatusCode.Forbidden, status.StatusCode);
    }
}
