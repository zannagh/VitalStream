// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Tests;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Series.SeriesCalls;

namespace VitalStream.Web.Tests.Series;

/// <summary>What a series holds: the whole range, its edges, buckets and what was left out. Every payload is made up.</summary>
[Trait("Db", "Postgres")]
public sealed class SeriesReadTests
{
    [PostgresFact]
    public async Task ARange_HoldsAllItsSamples_OldestFirst_StartInclusiveEndExclusive()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 250, Number);
        await browser.UseTokenAsync();

        var all = await browser.SeriesJsonAsync();
        var part = await browser.SeriesJsonAsync(1_000_000, 4_000_000);
        var empty = await browser.SeriesJsonAsync(900_000_000);

        Assert.Equal("raw", all.GetProperty("mode").GetString());
        Assert.Equal(250, all.Starts().Length);
        Assert.True(all.Starts().Zip(all.Starts().Skip(1)).All(pair => pair.First < pair.Second));
        Assert.Null(all.GetProperty("limit").GetString());
        Assert.Equal(new[] { 1_000_000L, 2_000_000L, 3_000_000L }, part.Starts());
        Assert.Equal(1_000_500, part.GetProperty("points")[0].GetProperty("endUs").GetInt64());
        Assert.Empty(empty.Starts());
        Assert.Equal(0, empty.GetProperty("rows").GetInt32());
    }

    [PostgresFact]
    public async Task ManyPoints_ComeAsBuckets_AndANarrowRangeAsPoints()
    {
        const int PerBatch = 500;
        const int Batches = 7;
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        for (var batch = 0; batch < Batches; batch++)
        {
            await UploadAsync(host, userId, phone, PerBatch, Number, firstUs: batch * PerBatch * 1_000_000L);
        }

        await browser.UseTokenAsync();

        var all = await browser.SeriesJsonAsync();
        var narrow = await browser.SeriesJsonAsync(0, 10_000_000);

        var buckets = all.GetProperty("buckets").EnumerateArray().ToList();
        Assert.Equal("buckets", all.GetProperty("mode").GetString());
        Assert.InRange(buckets.Count, 1, SeriesBucketing.Buckets);
        Assert.Equal(PerBatch * Batches, buckets.Sum(b => b.GetProperty("count").GetInt32()));
        Assert.Equal(0, buckets.Min(b => b.GetProperty("min").GetDouble()));
        Assert.Equal(PerBatch - 1, buckets.Max(b => b.GetProperty("max").GetDouble()));
        Assert.Empty(all.Starts());
        Assert.Equal(10, narrow.Starts().Length);
    }

    [PostgresFact]
    public async Task WhatHasNoPoint_IsCountedByReason_AndCategoriesAreMarked()
    {
        const string Sleep = "HKCategoryTypeIdentifierSleepAnalysis";
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        string[] payloads = ["""{"value":1,"unit":"lb"}""", "not a number", """{"value":2,"unit":"kg"}""", """{"value":3,"unit":"kg"}"""];
        await UploadAsync(host, userId, phone, payloads.Length, i => payloads[i]);
        await UploadAsync(host, userId, phone, 1, _ => """{"kind":"category","value":4}""", type: Sleep, group: "sleep");
        await browser.UseTokenAsync();

        var mixed = await browser.SeriesJsonAsync();
        var sleep = await browser.SeriesJsonAsync(type: Sleep);

        var omitted = mixed.GetProperty("omitted");
        Assert.Equal("kg", mixed.GetProperty("unit").GetString());
        Assert.Equal(2, mixed.Starts().Length);
        Assert.Equal(1, omitted.GetProperty("noNumber").GetInt32());
        Assert.Equal(1, omitted.GetProperty("otherUnit").GetInt32());
        Assert.False(mixed.GetProperty("category").GetBoolean());
        Assert.True(sleep.GetProperty("category").GetBoolean());
        Assert.Single(sleep.Starts());
    }
}
