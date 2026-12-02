// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// Who may write what: never through a blocked type, a restricted type outside the credential's consent, or a group scope
/// beyond the group's standard types; never with a credential row put back in the database; and a write is visible only
/// to the credential that made it.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class WriteSecurityTests
{
    [PostgresFact]
    public async Task GroupScope_CoversStandardTypesOnly_NotRestrictedOrBlockedOnes()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["vitals"]);
        using var owned = consumer;

        using var heart = await PostAsync(consumer, Request("h", HeartRate, flows.NowUs, 60, "count/min"));
        using var glucose = await PostAsync(consumer, Request("g", Glucose, flows.NowUs, 100, "mg/dL"));
        using var insulin = await PostAsync(consumer, Request("i", Insulin, flows.NowUs, 1, "IU"));

        Assert.Equal(HttpStatusCode.Accepted, heart.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, glucose.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, insulin.StatusCode);
    }

    [PostgresFact]
    public async Task GroupWithoutStandardTypes_CannotBeGranted_AndBlockedTypesNeverCanBe()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);

        using var reproductive = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: [], writes: ["reproductive"]));
        using var insulin = await CredentialFlows.CreateAsync(browser, CredentialFlows.Body(read: [], writes: [Insulin], consent: [Insulin]));

        Assert.False(reproductive.IsSuccessStatusCode);
        Assert.False(insulin.IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task ReadOnlyCredential_CannotWrite()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync([], read: ["body"]);
        using var owned = consumer;

        using var response = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [PostgresFact]
    public async Task RevokedCredentialRowPutBackInTheDatabase_NeitherReadsNorWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        var (id, consumer) = await flows.ConsumerAsync(["body"], read: ["body"]);
        using var owned = consumer;
        var before = await CredentialFlows.RowAsync(host, flows.UserId, id);
        var wraps = await CredentialFlows.WrapsAsync(host, flows.UserId, id);
        (await CredentialFlows.RevokeAsync(flows.Browser, id)).EnsureSuccessStatusCode();

        // A database writer restores the old row, its tag and its wraps (for example from a backup).
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, before.RevokedAt)
                .SetProperty(c => c.RowMac, before.RowMac)
                .SetProperty(c => c.AccessWrapNonce, before.AccessWrapNonce)
                .SetProperty(c => c.AccessWrapCiphertext, before.AccessWrapCiphertext)
                .SetProperty(c => c.SealedAccessKey, before.SealedAccessKey));
            context.KeyWraps.AddRange(wraps);
            await context.SaveChangesAsync();
        }

        using var me = await consumer.MeAsync();
        using var write = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, write.StatusCode);
    }

    [PostgresFact]
    public async Task DeviceRowInsertedInTheDatabase_WithItsOwnKey_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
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

    [PostgresFact]
    public async Task UnpairedPhoneRevivedInTheDatabase_GetsNoWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await StartAsync(host);
        host.Clock.Now += TimeSpan.FromMinutes(1);
        using var newer = await Devices.SyntheticPhone.PairAsync(host, flows.Browser);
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
