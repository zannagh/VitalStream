// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Series.SeriesCalls;

namespace VitalStream.Web.Tests.Series;

/// <summary>Its own limits, samples that run into a range, and refusals of odd input. Every payload is made up.</summary>
[Trait("Db", "Postgres")]
public sealed class SeriesReviewTests
{
    private const string Sleep = "HKCategoryTypeIdentifierSleepAnalysis";

    [PostgresFact]
    public async Task ManyCharts_NeverStandInTheWayOfLocking()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();

        for (var call = 0; call < IdentityLimiters.AuthRequestsPerMinute; call++)
        {
            using var series = await browser.SeriesAsync();
        }

        using var locking = await browser.PostAsync("/account/lock");

        Assert.Equal(HttpStatusCode.NoContent, locking.StatusCode);
    }

    [PostgresFact]
    public async Task AnAccountsChartReads_HaveALimitOfTheirOwn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();
        var limiters = host.Factory.Services.GetRequiredService<IdentityLimiters>();
        Assert.True(limiters.SeriesAccounts.TryAcquire(IdentityLimiters.AccountKey(userId), IdentityLimiters.SeriesRequestsPerMinute));

        using var series = await browser.SeriesAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, series.StatusCode);
    }

    [PostgresFact]
    public async Task ALongPayload_IsCountedAsTooLarge_NotAsWithoutANumber()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 1, _ => $$"""{"value":1,"unit":"count","note":"{{new string('a', 5000)}}"}""");
        await browser.UseTokenAsync();

        var omitted = (await browser.SeriesJsonAsync()).GetProperty("omitted");

        Assert.Equal(1, omitted.GetProperty("tooLarge").GetInt32());
        Assert.Equal(0, omitted.GetProperty("noNumber").GetInt32());
    }

    [PostgresTheory]
    [InlineData("application/json; charset=bogus")]
    [InlineData("application/x-www-form-urlencoded; charset=bogus")]
    public async Task AnUnknownCharset_IsABadRequest(string contentType)
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await PairedAsync(host);
        await browser.UseTokenAsync();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes("""{"type":"t"}"""));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);

        using var response = await browser.PostContentAsync(SeriesEndpoints.Path, content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [PostgresFact]
    public async Task ASampleThatRunsIntoTheRange_IsIncluded_OnlyWhileItStillRuns()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 1, _ => """{"kind":"category","value":4}""", span: (1_000, 9_000), type: Sleep, group: "sleep");
        await browser.UseTokenAsync();

        var running = await browser.SeriesJsonAsync(5_000, 20_000, Sleep);
        var ended = await browser.SeriesJsonAsync(9_000, 20_000, Sleep);
        var whole = await browser.SeriesJsonAsync(1_000, 20_000, Sleep);
        var open = await browser.SeriesJsonAsync(type: Sleep);

        Assert.Equal(new[] { 1_000L }, running.Starts());
        Assert.Equal(1, running.GetProperty("startedBefore").GetInt32());
        Assert.Empty(ended.Starts());
        Assert.All([whole, open], view => Assert.Equal(new[] { 1_000L }, view.Starts()));
        Assert.All([ended, whole, open], view => Assert.Equal(0, view.GetProperty("startedBefore").GetInt32()));
    }

    [PostgresFact]
    public async Task InBuckets_ASampleThatRunsIn_CountsOnce_AtTheRangesStart()
    {
        const long From = 1_000_000_000_000;
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 1, Number, span: (0, From + 5));
        for (var batch = 0; batch < 7; batch++)
        {
            await UploadAsync(host, userId, phone, 500, Number, firstUs: From + (batch * 500 * 1_000_000L));
        }

        await browser.UseTokenAsync();

        var view = await browser.SeriesJsonAsync(From);

        var buckets = view.GetProperty("buckets").EnumerateArray().ToList();
        Assert.Equal(3501, buckets.Sum(b => b.GetProperty("count").GetInt32()));
        Assert.Equal(From, buckets[0].GetProperty("startUs").GetInt64());
        Assert.True(view.GetProperty("bucketUs").GetInt64() < 10_000_000);
    }

    [PostgresFact]
    public async Task ALimitReachedBeforeTheSamplesRunningIn_IsNamed()
    {
        await using var host = SeriesLimitTests.Start(new() { MaxRows = 2, ChunkRows = 2 });
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadAsync(host, userId, phone, 1, Number, span: (0, 50_000_000));
        await UploadAsync(host, userId, phone, 2, Number, firstUs: 20_000_000);
        await browser.UseTokenAsync();

        var view = await browser.SeriesJsonAsync(10_000_000);

        Assert.Equal("rows", view.GetProperty("limit").GetString());
        Assert.Equal(10_000_000, view.GetProperty("coveredFromUs").GetInt64());
        Assert.Equal(2, view.Starts().Length);
    }
}
