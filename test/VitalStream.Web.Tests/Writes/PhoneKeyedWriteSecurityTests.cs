// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>
/// Who may write what on an account made by phone setup, whose write clients sign under the phone's write grant: never a
/// blocked group or a type beyond the group's standard ones, never a reader, never with a credential row put back in the
/// database; and a write reaches only its own account's phone.
/// </summary>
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

    [PostgresFact]
    public async Task GroupWithoutStandardTypes_CannotBeGranted_AndBlockedTypesNeverCanBe()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        using var signer = SigningKeys.Create();
        var signingKey = SigningKeys.PublicKeyBytes(signer);

        using var body = await CredentialFlows.CreateAsync(flows.Browser, WriterBody(["body"], signingKey));
        using var reproductive = await CredentialFlows.CreateAsync(flows.Browser, WriterBody(["reproductive"], signingKey));
        using var insulin = await CredentialFlows.CreateAsync(flows.Browser, WriterBody([Insulin], signingKey, consent: [Insulin]));

        Assert.True(body.IsSuccessStatusCode);
        Assert.False(reproductive.IsSuccessStatusCode);
        Assert.False(insulin.IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task Reader_CannotWrite()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (_, reader) = await flows.ReaderAsync("body");
        using var owned = reader;
        using var readable = await reader.SendAsync(HttpMethod.Get, ApiReadFlows.SamplesPath(BodyMass));

        using var response = await PostAsync(reader, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.OK, readable.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync());
        await using var context = host.Contexts.For(flows.UserId);
        Assert.Equal(0, await context.WriteQueue.CountAsync());
    }

    [PostgresFact]
    public async Task RevokedWriterPutBackInTheDatabase_WithItsWriteGrant_NeitherSignsInNorWrites()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (id, writer) = await flows.ConsumerAsync(["body"]);
        using var owned = writer;
        using (var before = await PostAsync(writer, Request("before", BodyMass, flows.NowUs, 70, "kg")))
        {
            Assert.Equal(HttpStatusCode.Accepted, before.StatusCode);
        }

        var row = await CredentialFlows.RowAsync(host, flows.UserId, id);
        var granted = await CredentialFlows.GrantedKeysAsync(host, flows.UserId, id);
        Assert.NotEmpty(granted.Grants);
        (await CredentialFlows.RevokeAsync(flows.Browser, id)).EnsureSuccessStatusCode();
        Assert.Empty((await CredentialFlows.GrantedKeysAsync(host, flows.UserId, id)).Grants);

        // A database writer restores the old row, its tag and the phone's write grant (for example from a backup).
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteUpdateAsync(u => u
                .SetProperty(c => c.RevokedAt, row.RevokedAt)
                .SetProperty(c => c.RowMac, row.RowMac));
        }

        await CredentialFlows.RestoreGrantedKeysAsync(host, flows.UserId, granted);

        using var me = await writer.MeAsync();
        using var write = await PostAsync(writer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, write.StatusCode);
    }

    [PostgresFact]
    public async Task OtherAccountsWrites_NeverReachThisAccountsPhone()
    {
        await using var host = IdentityHost.Start();
        await using var first = await PhoneKeyedAsync(host);
        await using var second = await PhoneKeyedAsync(host);
        var (_, mine) = await first.ConsumerAsync(["body"]);
        using var owned = mine;
        var id = (await JsonAsync(await PostAsync(mine, Request("k", BodyMass, first.NowUs, 70, "kg")))).GetProperty("id").GetGuid();

        var theirs = await second.FetchAsync();
        using var theirReport = await second.AckAsync(id, new { outcome = "rejected", reason = "declined" });
        var own = await first.FetchAsync();

        Assert.Empty(theirs);
        Assert.Equal(HttpStatusCode.NotFound, theirReport.StatusCode);
        Assert.Equal(id, Assert.Single(own).GetProperty("id").GetGuid());
        Assert.Equal(WriteStatus.Leased, (await first.RowAsync(id)).Status);
    }
}
