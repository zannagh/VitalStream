// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// Writes on an account whose server holds the keys: a second phone revived in the database, and the write status a
/// client reads with <c>writes:read</c>, which a phone-keyed account's write clients never hold. They go with the
/// server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWriteSecurityTests
{
    [PostgresFact]
    public async Task UnpairedPhoneRevivedInTheDatabase_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await Devices.SyntheticPhone.SeededAsync(host, flows.UserId);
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
    public async Task WriteStatus_IsVisibleToItsCreatorOnly_AndOnlyWithWritesRead()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, creator) = await flows.ConsumerAsync(["body"]);
        var (_, other) = await flows.ConsumerAsync(["body"]);
        var (_, blind) = await flows.ConsumerAsync(["body"], readsOwnWrites: false);
        using var a = creator;
        using var b = other;
        using var c = blind;
        var id = (await JsonAsync(await PostAsync(creator, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        var blindId = (await JsonAsync(await PostAsync(blind, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        using var own = await creator.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id);
        using var foreign = await other.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id);
        using var unscoped = await blind.SendAsync(HttpMethod.Get, "/api/v1/writes/" + blindId);

        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("Pending", (await JsonAsync(own)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unscoped.StatusCode);
    }

    [PostgresFact]
    public async Task OtherAccountsWrites_AreNeverVisible()
    {
        await using var host = IdentityHost.Start();
        await using var first = await StartAsync(host);
        await using var second = await StartAsync(host);
        var (_, mine) = await first.ConsumerAsync(["body"]);
        var (_, theirs) = await second.ConsumerAsync(["body"]);
        using var a = mine;
        using var b = theirs;
        var id = (await JsonAsync(await PostAsync(mine, Request("k", BodyMass, first.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        using var response = await theirs.SendAsync(HttpMethod.Get, "/api/v1/writes/" + id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(first.Phone.DeviceId, (await first.RowAsync(id)).DeviceId);
    }
}
