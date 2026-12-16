// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>Write scopes and the write queue's phone on an account made by phone setup, whose write clients sign under the phone's write grant.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneKeyedWriteSecurityTests
{
    [PostgresFact]
    public async Task GroupScope_CoversStandardTypesOnly_NotRestrictedOrBlockedOnes()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["vitals"]);
        using var owned = consumer;

        using var heart = await PostAsync(consumer, Request("h", HeartRate, flows.NowUs, 60, "count/min"));
        using var glucose = await PostAsync(consumer, Request("g", Glucose, flows.NowUs, 100, "mg/dL"));
        using var insulin = await PostAsync(consumer, Request("i", Insulin, flows.NowUs, 1, "IU"));

        Assert.Equal(HttpStatusCode.Accepted, heart.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, glucose.StatusCode);

        // The scope refusal is a bare 403; every refusal of the phone's write grant or signature carries a problem title.
        Assert.Empty(await glucose.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, insulin.StatusCode);
    }

    [PostgresFact]
    public async Task DeviceRowInsertedInTheDatabase_WithItsOwnKey_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using var attackerKey = VitalStream.Crypto.Keys.GroupKeys.Create();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            // More newer rows than an account may ever hold, so the real phone would fall off any cut taken before the grant check.
            context.Devices.AddRange(Enumerable.Range(1, 2 * Authentication.Devices.DevicePolicy.MaxDevices).Select(i => new Device
            {
                Id = Guid.NewGuid(), UserId = flows.UserId, Model = "Inserted", OsVersion = "0", CreatedAt = host.Clock.Now.AddMinutes(i),
                ExpiresAt = host.Clock.Now.AddDays(30), PublicKey = VitalStream.Crypto.Keys.GroupKeys.PublicKeyBytes(attackerKey),
                TokenHash = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),
            }));
            await context.SaveChangesAsync();
        }

        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        Assert.Equal(flows.Phone.DeviceId, (await flows.RowAsync(id)).DeviceId);

        // With the real phone's key swapped in the database too, nothing is left to seal to.
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.Where(d => d.Id == flows.Phone.DeviceId)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.PublicKey, VitalStream.Crypto.Keys.GroupKeys.PublicKeyBytes(attackerKey)));
        }

        using var refused = await PostAsync(consumer, Request("k2", BodyMass, flows.NowUs, 70, "kg"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }
}
