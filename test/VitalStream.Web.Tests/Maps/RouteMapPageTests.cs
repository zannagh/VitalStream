// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Web.Maps;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Maps;

/// <summary>Workout routes on the context page. Positions are made up, near 0,0.</summary>
[Trait("Db", "Postgres")]
public sealed class RouteMapPageTests
{
    private const string Latitude = "0.012345";

    private const long Minute = 60_000_000L;

    // Above a view's 8 KiB, as a phone's padded chunks are, so only the whole read opens them.
    private static readonly string Pad = new('0', 9000);

    [PostgresFact]
    public async Task ARoute_IsItsOwnLayerWithItsWorkout_AndTwoTimelineRows_WhileContextDataIsOff()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":52}""", 0, 40 * Minute);

        var page = await ShowAsync(browser);

        Assert.Contains("data-part=\"routes\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Walking, 00:00 to 00:40\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-path=\"" + Latitude + ",0.002 ", page.Html, StringComparison.Ordinal);
        Assert.Contains("Workout started", page.Text, StringComparison.Ordinal);
        Assert.Contains("Workout ended", page.Text, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Running figure\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Walking figure\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Incomplete", page.Text, StringComparison.Ordinal);
        MarkupAssert.NothingInline(page.Html);
        Assert.DoesNotContain(Latitude, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ALongRouteOf22Chunks_IsWholeAndInOrder_NextToASecondWorkoutOfTheDay()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadSeriesAsync(host, userId, phone, 0, 180 * Minute, chunks: 22, firstLatitude: 0.01);
        await UploadSeriesAsync(host, userId, phone, 300 * Minute, 360 * Minute, chunks: 2, firstLatitude: 0.05);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":52}""", 0, 180 * Minute);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":37}""", 300 * Minute, 360 * Minute);

        var page = await ShowAsync(browser);

        Assert.Contains("data-label=\"Walking, 00:00 to 03:00\" data-path=\"0.01,0.002 0.0101,0.002 ", page.Html, StringComparison.Ordinal);
        Assert.Contains(" 0.0318,0.002 0.0319,0.002\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Running, 05:00 to 06:00\" data-path=\"0.05,0.002 ", page.Html, StringComparison.Ordinal);
        Assert.Equal(2, Count(page.Text, "Workout started"));
        Assert.DoesNotContain("Incomplete", page.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task InsideTheWorkoutsWindow_ThePhonesPointsGiveWay_BothEndsIncluded_WithOneCountOnMapAndTimeline()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        (await browser.PostAsync("/account/context/enable")).EnsureSuccessStatusCode();
        await UploadRouteAsync(host, userId, phone);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":52}""", 2 * Minute, 40 * Minute);
        foreach (var (latitude, atUs) in new[] { ("0.0201", 2 * Minute), ("0.0202", 40 * Minute), ("0.0301", (2 * Minute) - 1), ("0.0302", (40 * Minute) + 1) })
        {
            var payload = $$$"""{"location":{"latitude":{{{latitude}}},"longitude":0.002,"accuracyMeters":5,"source":"other"}}""";
            await UploadAsync(host, userId, phone, "location", "VitalStreamContextLocation", payload, atUs, atUs);
        }

        var page = await ShowAsync(browser);

        Assert.DoesNotContain("data-latitude=\"0.0201\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-latitude=\"0.0202\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-latitude=\"0.0301\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-latitude=\"0.0302\"", page.Html, StringComparison.Ordinal);
        Assert.Equal(2, Count(page.Text, "2 phone points hidden during the workout"));
    }

    [PostgresFact]
    public async Task ThePhonesWorkoutEvents_AndTheRoute_GiveOneStartAndOneEndRow_AndTheEventsStayOnTheMap()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        (await browser.PostAsync("/account/context/enable")).EnsureSuccessStatusCode();
        await UploadRouteAsync(host, userId, phone);
        foreach (var (source, atUs) in new[] { ("workoutStart", Minute), ("workoutEnd", 20 * Minute) })
        {
            var payload = $$$"""{"location":{"latitude":0.0401,"longitude":0.002,"accuracyMeters":5,"source":"{{{source}}}"}}""";
            await UploadAsync(host, userId, phone, "location", DayLocationReader.WorkoutType, payload, atUs, atUs);
        }

        var page = await ShowAsync(browser);

        Assert.Equal(1, Count(page.Text, "Workout started"));
        Assert.Equal(1, Count(page.Text, "Workout ended"));
        Assert.Contains("data-kind=\"workoutStart\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-kind=\"workoutEnd\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("Workout route, 00:00 to 00:30, 3 route points", page.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AWorkoutPastTheFirstPageOfWorkouts_StillNamesItsRoute()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":52}""", 0, 40 * Minute);
        for (var batch = 0; batch < 2; batch++)
        {
            var first = (600 + (batch * 120)) * Minute;
            var (later, key) = await SyntheticBatch.SealAsync(
                host, userId, [.. Enumerable.Range(0, 110).Select(_ => Guid.NewGuid())], group: "workouts", type: DayRouteReader.WorkoutType,
                payload: _ => """{"kind":"workout","workoutActivityType":13}""", firstUs: first);
            using var owned = key;
            await UploadTests.UploadAsync(phone, later);
        }

        var page = await ShowAsync(browser);

        Assert.Contains("data-label=\"Walking, 00:00 to 00:40\"", page.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task ALockedSession_ReadsNoRoute()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);
        using var scope = host.Factory.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<SampleBrowser>();

        Assert.Null(await DayRouteReader.ReadAsync(reader, userId, Guid.NewGuid(), 0, 24 * 60 * Minute, CancellationToken.None));
    }

    [PostgresFact]
    public async Task AnAnchoredManifestWithoutTheRoutesGroup_HasNoRoutes_AndThePageShowsNone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);

        // Fresh anchors adopt the first manifest they are asked about, so each signed one below is the anchored one.
        Assert.True(await new RoutesGroup(host.Contexts, SyntheticKeys.Anchors()).IsOnAsync(userId, CancellationToken.None));
        await SignManifestAsync(host, userId, withRoutes: true);
        Assert.True(await new RoutesGroup(host.Contexts, SyntheticKeys.Anchors()).IsOnAsync(userId, CancellationToken.None));
        await SignManifestAsync(host, userId, withRoutes: false);
        Assert.False(await new RoutesGroup(host.Contexts, SyntheticKeys.Anchors()).IsOnAsync(userId, CancellationToken.None));

        // For the server's own anchors this manifest is not the anchored one either: no route.
        var page = await ShowAsync(browser);

        Assert.DoesNotContain("data-part=\"routes\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Workout started", page.Text, StringComparison.Ordinal);
    }

    private static async Task SignManifestAsync(IdentityHost host, Guid userId, bool withRoutes)
    {
        using var identity = SigningKeys.Create();
        using var queue = SigningKeys.Create();
        await using var writer = host.Contexts.For(userId);
        var user = await writer.Users.SingleAsync();
        var keys = await writer.GroupKeys.AsNoTracking().Where(k => withRoutes || k.Group != TypeGroup.Routes).ToListAsync();
        user.IdentityPublicKey = SigningKeys.PublicKeyBytes(identity);
        user.Manifest = ManifestSigner.Sign(ManifestRows.Build(user, user.ManifestCounter + 1, SigningKeys.PublicKeyBytes(queue), keys, null), identity);
        await writer.SaveChangesAsync();
    }

    private static async Task<PageResult> ShowAsync(Browser browser) => await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    // A route of 00:00 to 00:30 in two padded chunks, with its summary: points at 1, 10 and 20 minutes.
    private static async Task UploadRouteAsync(IdentityHost host, Guid userId, SyntheticPhone phone)
    {
        var series = Guid.NewGuid();
        string[] payloads =
        [
            """{"kind":"series","series":{"count":3,"chunks":2}}""",
            $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":0,"points":[[60,{{{Latitude}}},0.002,5,4],[600,0.013,0.002,5,4]]},"pad":"{{{Pad}}}"}""",
            $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":1,"points":[[1200,0.014,0.002,5,4]]},"pad":"{{{Pad}}}"}""",
        ];
        await UploadBatchAsync(host, userId, phone, [series, Guid.NewGuid(), Guid.NewGuid()], i => payloads[i], (0, 30 * Minute));
    }

    // A series of ten points per chunk, latitudes rising by 0.0001 from the first, the chunks in reverse upload order.
    private static async Task UploadSeriesAsync(IdentityHost host, Guid userId, SyntheticPhone phone, long startUs, long endUs, int chunks, double firstLatitude)
    {
        var series = Guid.NewGuid();
        var step = (endUs - startUs) / 1_000_000.0 / (chunks * 10);
        string ChunkPayload(int index)
        {
            var rows = string.Join(',', Enumerable.Range(0, 10).Select(k =>
                string.Create(CultureInfo.InvariantCulture, $"[{((index * 10) + k) * step:0.###},{firstLatitude + (((index * 10) + k) * 0.0001):0.0000},0.002,5,4]")));
            return $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":{{{index}}},"points":[{{{rows}}}]}}""";
        }

        var summary = $$$"""{"kind":"series","series":{"count":{{{chunks * 10}}},"chunks":{{{chunks}}}}}""";
        var uuids = Enumerable.Range(0, chunks + 1).Select(i => i == 0 ? series : Guid.NewGuid()).ToList();
        await UploadBatchAsync(host, userId, phone, uuids, i => i == 0 ? summary : ChunkPayload(chunks - i), (startUs, endUs));
    }

    private static async Task UploadAsync(IdentityHost host, Guid userId, SyntheticPhone phone, string group, string type, string payload, long startUs, long endUs)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: group, type: type, payload: _ => payload, span: (startUs, endUs));
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }

    private static async Task UploadBatchAsync(IdentityHost host, Guid userId, SyntheticPhone phone, List<Guid> uuids, Func<int, string> payload, (long StartUs, long EndUs) span)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, uuids, group: "routes", type: DayRouteReader.RouteType, payload: payload, span: span);
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
