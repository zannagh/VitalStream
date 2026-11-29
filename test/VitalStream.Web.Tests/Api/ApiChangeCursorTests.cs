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
/// Change cursors move past other groups' rows once nothing more is waiting, and expire before the deletions a client
/// has not seen yet could be purged. Range queries look back a bounded span for samples that began earlier.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiChangeCursorTests
{
    [PostgresFact]
    public async Task CaughtUpCursor_MovesPastRowsOfGroupsItCannotRead()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var (id, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;
        var start = (await OkAsync(consumer, ChangesPath())).GetProperty("nextCursor").GetString()!;
        await UploadAsync(host, userId, phone, 3, "vitals", HeartType);

        var after = await OkAsync(consumer, ChangesPath(cursor: start));

        Assert.Empty(after.GetProperty("changes").EnumerateArray());
        long newest;
        await using (var context = host.Contexts.For(userId))
        {
            newest = await context.Samples.MaxAsync(s => s.ChangeSeq);
        }

        var cursors = host.Factory.Services.GetRequiredService<ApiCursors>();
        Assert.True(cursors.TryOpenChanges(id, after.GetProperty("nextCursor").GetString()!, out var position, out _));
        Assert.Equal(newest, position);
        var steps = await UploadAsync(host, userId, phone, 1);
        Assert.Equal(steps, Uuids((await OkAsync(consumer, ChangesPath(cursor: after.GetProperty("nextCursor").GetString()))).GetProperty("changes")));
    }

    [PostgresFact]
    public async Task ChangeCursor_ExpiresUnlessItsClientCatchesUp()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        await UploadAsync(host, userId, phone, 3);
        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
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
    public async Task RangeQuery_LooksBackOnlyTheMaximumSampleSpan()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await AccountAsync(host);
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 1);
        const long Start = -2 * ApiReadLimits.MaxSampleSpanUs;
        await using (var context = host.Contexts.For(userId))
        {
            await context.Samples.Where(s => s.Uuid == uuids[0]).ExecuteUpdateAsync(u => u.SetProperty(s => s.StartUs, Start));
        }

        var (_, consumer) = await ConsumerAsync(host, browser, "activity");
        using var c = consumer;

        Assert.Empty((await OkAsync(consumer, SamplesPath(fromUs: 0))).GetProperty("samples").EnumerateArray());
        Assert.Equal(uuids, Uuids((await OkAsync(consumer, SamplesPath(fromUs: Start))).GetProperty("samples")));
        Assert.Equal(uuids, Uuids((await OkAsync(consumer, SamplesPath())).GetProperty("samples")));
    }
}
