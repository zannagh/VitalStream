// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>Pages, ranges, page limits, the row budget, and the change feed following uploads and deletes.</summary>
[Trait("Db", "Postgres")]
public sealed class ApiReadPagingTests
{
    [PostgresFact]
    public async Task Samples_PageByStartTime_AcrossEqualStarts_WithoutGapsOrRepeats()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var first = await UploadAsync(host, userId, phone, 3);
        var second = await UploadAsync(host, userId, phone, 3); // the same start times as the first batch
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;

        var all = await AllSamplesAsync(consumer, limit: 2);

        Assert.Equal(first.Concat(second).Order(), all.Select(s => s.GetProperty("uuid").GetGuid()).Order());
        Assert.Equal(all.Select(s => s.GetProperty("startUs").GetInt64()).Order(), all.Select(s => s.GetProperty("startUs").GetInt64()));
        Assert.All(all, s => Assert.True(s.TryGetProperty("ciphertext", out _)));
        Assert.Equal(
            ["synthetic0", "synthetic0", "synthetic1", "synthetic1", "synthetic2", "synthetic2"],
            WebhookDeliveryTests.Open(await OkAsync(consumer, SamplesPath())));
        Assert.Null((await OkAsync(consumer, SamplesPath(limit: 6))).GetProperty("nextCursor").GetString());
    }

    [PostgresFact]
    public async Task Samples_InARange_AreThoseOverlappingIt()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 4);
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;

        Assert.Equal(new[] { uuids[1] }, Uuids((await OkAsync(consumer, SamplesPath(fromUs: 1_000_000, toUs: 2_000_000))).GetProperty("records")));
        Assert.Equal(new[] { uuids[1], uuids[2] }, Uuids((await OkAsync(consumer, SamplesPath(fromUs: 1_000_499, toUs: 2_000_001))).GetProperty("records")));
        Assert.Empty((await OkAsync(consumer, SamplesPath(fromUs: 1_000_500, toUs: 2_000_000))).GetProperty("records").EnumerateArray());
    }

    [PostgresFact]
    public async Task BadQueries_AreRefused()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (_, _, phone) = account;
        using var owned = phone;
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;

        foreach (var path in new[]
        {
            SamplesPath(limit: 0),
            SamplesPath(limit: 501),
            SamplesPath("HKQuantityTypeIdentifierNotAType"),
            SamplesPath(fromUs: 5, toUs: 5),
            ChangesPath(limit: 0),
            ChangesPath(limit: 501),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(consumer, path));
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, SamplesPath(limit: 500)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(consumer, "/api/v1/samples/" + Guid.NewGuid()));
        consumer.Credential = string.Empty;
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(consumer, SamplesPath()));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(consumer, ChangesPath()));
    }

    [PostgresFact]
    public async Task RowBudget_ChargesRequestedPageSizes_PerCredential_UntilTheWindowRollsOver()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (_, _, phone) = account;
        using var owned = phone;
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        var (_, other) = await ConsumerAsync(host, account, "activity");
        using var c1 = consumer;
        using var c2 = other;

        for (var i = 0; i < IdentityLimiters.CredentialRowsPerMinute / 500; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, ChangesPath(limit: 500)));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(consumer, ChangesPath(limit: 1)));
        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(consumer, SamplesPath(limit: 1)));
        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(consumer, "/api/v1/types"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(other, "/api/v1/types"));

        host.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(consumer, "/api/v1/sync-status"));
    }

    [PostgresFact]
    public async Task Changes_FollowUploadsAndDeletes_FromTheLastCursor()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        var (userId, _, phone) = account;
        using var owned = phone;
        var uuids = await UploadAsync(host, userId, phone, 3);
        var (_, consumer) = await ConsumerAsync(host, account, "activity");
        using var c = consumer;

        var start = await OkAsync(consumer, ChangesPath(limit: 2));
        Assert.True(start.GetProperty("hasMore").GetBoolean());
        var rest = await OkAsync(consumer, ChangesPath(cursor: start.GetProperty("nextCursor").GetString()));
        Assert.False(rest.GetProperty("hasMore").GetBoolean());
        Assert.Equal(uuids.Order(), Uuids(start.GetProperty("records")).Concat(Uuids(rest.GetProperty("records"))).Order());
        var cursor = rest.GetProperty("nextCursor").GetString();

        using (var deleted = await phone.SendAsync(HttpMethod.Post, "/sync/v1/deletes", body: new { uuids = new[] { uuids[1] } }))
        {
            deleted.EnsureSuccessStatusCode();
        }

        var after = await OkAsync(consumer, ChangesPath(cursor: cursor));
        var change = Assert.Single(after.GetProperty("records").EnumerateArray());
        Assert.Equal(uuids[1], change.GetProperty("uuid").GetGuid());
        Assert.Equal("deleted", change.GetProperty("change").GetString());
        Assert.False(change.TryGetProperty("ciphertext", out _));
        Assert.Empty((await OkAsync(consumer, ChangesPath(cursor: after.GetProperty("nextCursor").GetString()))).GetProperty("records").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(consumer, "/api/v1/samples/" + uuids[1]));
        Assert.Equal(new[] { uuids[0], uuids[2] }, Uuids((await OkAsync(consumer, SamplesPath())).GetProperty("records")));
    }
}
