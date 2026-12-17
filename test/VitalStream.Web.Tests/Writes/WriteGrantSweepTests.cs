// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Writes;

/// <summary>Write grants go away with their credential, also when its row was hidden or changed in the database.</summary>
[Trait("Db", "Postgres")]
public sealed class WriteGrantSweepTests
{
    [PostgresFact]
    public async Task RevokingWhileTheRowIsHidden_StillWithdrawsTheGrant()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (id, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        var row = await CredentialFlows.RowAsync(host, flows.UserId, id);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Notices.Where(n => n.CredentialId == id).ExecuteUpdateAsync(u => u.SetProperty(n => n.CredentialId, (Guid?)null));
            await context.ApiCredentials.Where(c => c.Id == id).ExecuteDeleteAsync();
        }

        using var revoke = await CredentialFlows.RevokeAsync(flows.Browser, id);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            context.ApiCredentials.Add(row);
            await context.SaveChangesAsync();
        }

        using var write = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.NotFound, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);

        // The bare refusal of a withdrawn grant: the write was signed and the phone's grant stands.
        Assert.Empty(await write.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task RevokedAsLeaked_TheKeysQueuedWriteIsNotHandedToThePhone()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (id, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using var queued = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));
        var write = (await JsonAsync(queued)).GetProperty("id").GetGuid();
        Assert.Contains(await flows.FetchAsync(), w => w.GetProperty("id").GetGuid() == write);

        using var revoke = await CredentialFlows.RevokeAsync(flows.Browser, id, "leaked");
        host.Clock.Now += WriteLeases.LeaseTime + TimeSpan.FromSeconds(1);

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.DoesNotContain(await flows.FetchAsync(), w => w.GetProperty("id").GetGuid() == write);
    }

    [PostgresFact]
    public async Task ARowNobodyCanRead_LosesItsGrant_AndDoesNotStopTheSweep()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (live, a) = await flows.ConsumerAsync(["body"]);
        var (damaged, b) = await flows.ConsumerAsync(["body"]);
        a.Dispose();
        b.Dispose();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Database.ExecuteSqlAsync($"UPDATE api_credentials SET created_at = '99999-01-01 00:00:00+00' WHERE id = {damaged}");
        }

        var grants = host.Factory.Services.GetRequiredService<WriteGrants>();
        host.Clock.Now += WriteGrantSweep.Settle + TimeSpan.FromMinutes(1);
        await host.Factory.Services.GetRequiredService<WriteGrantSweep>().SweepOnceAsync(CancellationToken.None);

        Assert.True(grants.Allows(live, flows.UserId));
        Assert.False(grants.Allows(damaged, flows.UserId));
    }

    [PostgresFact]
    public async Task Sweep_WithdrawsGrantsOfMissingRevokedExpiredOrTamperedRows_AndLeavesLiveAndFreshOnes()
    {
        await using var host = IdentityHost.Start();
        await using var flows = await PhoneKeyedAsync(host);
        var (live, a) = await flows.ConsumerAsync(["body"]);
        var (revoked, b) = await flows.ConsumerAsync(["body"]);
        var (expired, c) = await flows.ConsumerAsync(["body"]);
        var (tampered, d) = await flows.ConsumerAsync(["body"]);
        using var owned = a;
        b.Dispose();
        c.Dispose();
        d.Dispose();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.ApiCredentials.Where(x => x.Id == revoked).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.RevokedAt, host.Clock.Now));
            await context.ApiCredentials.Where(x => x.Id == tampered).ExecuteUpdateAsync(u => u.SetProperty(x => x.Scopes, new[] { "write:vitals" }));
        }

        var grants = host.Factory.Services.GetRequiredService<WriteGrants>();
        var missing = Guid.NewGuid();
        var sweep = host.Factory.Services.GetRequiredService<WriteGrantSweep>();
        host.Clock.Now += WriteGrantSweep.Settle;
        grants.Grant(missing, flows.UserId);
        await sweep.SweepOnceAsync(CancellationToken.None);
        Assert.True(grants.Allows(missing, flows.UserId));
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.ApiCredentials.Where(x => x.Id == expired).ExecuteUpdateAsync(u => u.SetProperty(x => x.ExpiresAt, host.Clock.Now));
        }

        host.Clock.Now += WriteGrantSweep.Settle + TimeSpan.FromSeconds(1);
        await sweep.SweepOnceAsync(CancellationToken.None);

        Assert.True(grants.Allows(live, flows.UserId));
        Assert.False(grants.Allows(revoked, flows.UserId));
        Assert.False(grants.Allows(expired, flows.UserId));
        Assert.False(grants.Allows(tampered, flows.UserId));
        Assert.False(grants.Allows(missing, flows.UserId));
    }
}
