// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class PurgeTests
{
    [PostgresFact]
    public async Task Purge_RemovesDeadSessionsAndSpentTokens_AndKeepsLiveOnes()
    {
        await using var host = IdentityHost.Start();
        await host.SetupTokenAsync();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);
        var now = host.Clock.Now;
        var live = Session(userId, created: now, lastSeen: now);
        var idle = Session(userId, created: now, lastSeen: now - SessionPolicy.IdleTimeout);
        var expired = Session(userId, created: now - SessionPolicy.Lifetime, lastSeen: now);
        var pending = Invite(userId, expires: now.AddDays(1), used: null);
        await using (var context = host.Contexts.For(userId))
        {
            context.AddRange(live, idle, expired, pending);
            context.AddRange(Invite(userId, now.AddDays(1), used: now), Invite(userId, expires: now, used: null));
            await context.SaveChangesAsync();
        }

        await Purge(host).PurgeOnceAsync(CancellationToken.None);

        await using var check = host.Contexts.For(null);
        Assert.Equal([live.Id], await check.Sessions.IgnoreQueryFilters().Select(s => s.Id).ToListAsync());
        var tokens = await check.OneTimeTokens.IgnoreQueryFilters().ToListAsync();
        Assert.Equal(2, tokens.Count);
        Assert.Contains(tokens, t => t.IdHash.SequenceEqual(pending.IdHash));
        Assert.Contains(tokens, t => t.Purpose == TokenPurpose.Setup);
    }

    private static ExpiredRowPurge Purge(IdentityHost host)
    {
        return host.Factory.Services.GetServices<IHostedService>().OfType<ExpiredRowPurge>().Single();
    }

    private static Session Session(Guid userId, DateTimeOffset created, DateTimeOffset lastSeen) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        IdHash = SecretTokens.Hash(SecretTokens.New(32)),
        CreatedAt = created,
        LastSeenAt = lastSeen,
        ExpiresAt = created + SessionPolicy.Lifetime,
    };

    private static OneTimeToken Invite(Guid userId, DateTimeOffset expires, DateTimeOffset? used) => new()
    {
        IdHash = SecretTokens.Hash(SecretTokens.New(16)),
        Purpose = TokenPurpose.Invite,
        UserId = userId,
        ExpiresAt = expires,
        UsedAt = used,
    };
}
