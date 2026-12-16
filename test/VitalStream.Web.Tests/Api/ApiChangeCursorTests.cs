// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.ApiReads;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// Change cursors move past other groups' rows once nothing more is waiting, expire before the deletions a client has
/// not seen yet could be purged, and never move past what the change sequence has handed out. Range queries find
/// samples that began long before the range.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiChangeCursorTests
{
    private const long Forged = 9_000_000_000_000_000;

    [PostgresFact]
    public async Task CaughtUpCursor_MovesPastRowsOfGroupsItCannotRead()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var (id, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        var start = (await OkAsync(consumer, ChangesPath())).GetProperty("nextCursor").GetString()!;
        await UploadAsync(host, userId, phone, 3, "vitals", HeartType);

        var after = await OkAsync(consumer, ChangesPath(cursor: start));

        Assert.Empty(after.GetProperty("records").EnumerateArray());
        long newest;
        await using (var context = host.Contexts.For(userId))
        {
            newest = await context.Samples.MaxAsync(s => s.ChangeSeq);
        }

        var cursors = host.Factory.Services.GetRequiredService<ApiCursors>();
        Assert.True(cursors.TryOpenChanges(id, after.GetProperty("nextCursor").GetString()!, out var position, out _));
        Assert.Equal(newest, position);
        var steps = await UploadAsync(host, userId, phone, 1);
        Assert.Equal(steps, Uuids((await OkAsync(consumer, ChangesPath(cursor: after.GetProperty("nextCursor").GetString()))).GetProperty("records")));
    }

    [PostgresFact]
    public async Task ChangeCursor_ExpiresUnlessItsClientCatchesUp()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        await UploadAsync(host, userId, phone, 3);
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        var behind = (await OkAsync(consumer, ChangesPath(limit: 1))).GetProperty("nextCursor").GetString()!;
        var caughtUp = (await OkAsync(consumer, ChangesPath())).GetProperty("nextCursor").GetString()!;

        host.Clock.Advance(TimeSpan.FromDays(20));
        var renewed = (await OkAsync(consumer, ChangesPath(cursor: caughtUp))).GetProperty("nextCursor").GetString()!;
        var stillBehind = (await OkAsync(consumer, ChangesPath(limit: 1, cursor: behind))).GetProperty("nextCursor").GetString()!;
        host.Clock.Advance(TimeSpan.FromDays(20));

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, ChangesPath(cursor: renewed)));
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(consumer, ChangesPath(cursor: caughtUp)));
        Assert.Equal(HttpStatusCode.Gone, await StatusAsync(consumer, ChangesPath(cursor: stillBehind)));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, ChangesPath()));
    }

    [PostgresFact]
    public async Task CaughtUpCursor_StopsAtTheNewestIssuedChange_WhenARowCarriesALargerNumber()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 2);
        await using (var context = host.Contexts.For(userId))
        {
            // As someone who can write the database and switch the change trigger off.
            await context.Database.OpenConnectionAsync();
            await context.Database.ExecuteSqlRawAsync("SET session_replication_role = replica");
            await context.Database.ExecuteSqlAsync($"UPDATE samples SET change_seq = {Forged} WHERE uuid = {uuids[0]}");
            await context.Database.ExecuteSqlRawAsync("SET session_replication_role = origin");
        }

        var (id, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        var first = await OkAsync(consumer, ChangesPath());
        var cursors = host.Factory.Services.GetRequiredService<ApiCursors>();
        Assert.True(cursors.TryOpenChanges(id, first.GetProperty("nextCursor").GetString()!, out var position, out _));

        Assert.Equal(new[] { uuids[1] }, Uuids(first.GetProperty("records")));
        Assert.True(position < Forged);
        var later = await UploadAsync(host, userId, phone, 1);
        Assert.Equal(later, Uuids((await OkAsync(consumer, ChangesPath(cursor: first.GetProperty("nextCursor").GetString()))).GetProperty("records")));
    }

    [PostgresFact]
    public async Task RangeQuery_FindsSamplesThatStartedLongBefore_WithoutAFixedLookback()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 3);
        const long From = 1_500_000;
        const long LongAgo = From - (200L * 24 * 60 * 60 * 1_000_000);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Samples.Where(s => s.Uuid == uuids[0]).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartUs, LongAgo).SetProperty(s => s.EndUs, From + 1));
            await context.Samples.Where(s => s.Uuid == uuids[1]).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartUs, LongAgo).SetProperty(s => s.EndUs, From));
        }

        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;
        var first = await OkAsync(consumer, SamplesPath(limit: 1, fromUs: From));
        var second = await OkAsync(consumer, SamplesPath(limit: 1, fromUs: From, cursor: first.GetProperty("nextCursor").GetString()));

        Assert.Equal([uuids[0], uuids[2]], Uuids(first.GetProperty("records")).Concat(Uuids(second.GetProperty("records"))));
        Assert.Null(second.GetProperty("nextCursor").GetString());
        Assert.Equal(new[] { uuids[0], uuids[2] }, Uuids((await OkAsync(consumer, SamplesPath(fromUs: From, toUs: 3_000_000))).GetProperty("records")));
        Assert.Equal(new[] { uuids[0] }, Uuids((await OkAsync(consumer, SamplesPath(fromUs: From, toUs: From + 1))).GetProperty("records")));
        Assert.Equal(uuids[..2].Order(), Uuids((await OkAsync(consumer, SamplesPath(fromUs: LongAgo, toUs: LongAgo + 1))).GetProperty("records")).Order());
    }
}
