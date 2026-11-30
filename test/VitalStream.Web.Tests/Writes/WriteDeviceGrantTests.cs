// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>A device row made or changed in the database, without the device grant file, never fetches, reports or gets deletes.</summary>
[Trait("Db", "Postgres")]
public sealed class WriteDeviceGrantTests
{
    [PostgresFact]
    public async Task InsertedDeviceRow_CanNeitherFetchNorReportWrites_EvenWithAWriteMovedToIt()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var id = (await JsonAsync(await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg")))).GetProperty("id").GetGuid();
        var secret = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);
        var forgedId = Guid.NewGuid();
        using var key = GroupKeys.Create();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            context.Devices.Add(new Device
            {
                Id = forgedId, UserId = flows.UserId, Model = "Inserted", OsVersion = "0", CreatedAt = host.Clock.Now,
                ExpiresAt = host.Clock.Now.AddDays(30), PublicKey = GroupKeys.PublicKeyBytes(key), TokenHash = DeviceCredential.Hash(secret),
            });
            await context.SaveChangesAsync();
            await context.WriteQueue.Where(w => w.Id == id).ExecuteUpdateAsync(u => u.SetProperty(w => w.DeviceId, forgedId));
        }

        using var forged = SyntheticPhone.Forged(host, forgedId, secret);
        using var fetch = await forged.GetAsync("/sync/v1/writes");
        using var ack = await flows.AckAsync(id, new { outcome = "rejected", reason = "declined" }, forged);

        // Device secrets are stored keyed, so a row written into the database cannot even sign in as a phone.
        Assert.Equal(HttpStatusCode.Unauthorized, fetch.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, ack.StatusCode);
        Assert.Equal(WriteStatus.Pending, (await flows.RowAsync(id)).Status);
    }

    [PostgresFact]
    public async Task PhoneWhoseKeyWasSwappedInTheDatabase_GetsNoWritesAndNoDeletes()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var sample = Guid.NewGuid();
        await flows.WrittenAsync(consumer, sample);
        using var key = GroupKeys.Create();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PublicKey, GroupKeys.PublicKeyBytes(key)));
        }

        using var delete = await consumer.SendAsync(HttpMethod.Delete, "/api/v1/samples/" + sample);
        using var fetch = await flows.Phone.GetAsync("/sync/v1/writes");

        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        // The device grant file names the phone with its enrolled key only, so with its key swapped it cannot sign in.
        Assert.Equal(HttpStatusCode.Unauthorized, fetch.StatusCode);
    }
}
