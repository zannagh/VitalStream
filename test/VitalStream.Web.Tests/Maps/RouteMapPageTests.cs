// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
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

    [PostgresFact]
    public async Task ARoute_IsItsOwnLayerWithItsWorkout_AndTwoTimelineRows_WhileContextDataIsOff()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);
        await UploadAsync(host, userId, phone, "workouts", "HKWorkoutTypeIdentifier", """{"kind":"workout","workoutActivityType":52}""", 0, 40 * Minute);

        var page = await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

        Assert.Contains("data-part=\"routes\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Walking, 00:00 to 00:40\"", page.Html, StringComparison.Ordinal);
        Assert.Contains(Latitude + ",0.002 ", page.Html, StringComparison.Ordinal);
        Assert.Contains("Workout started", page.Text, StringComparison.Ordinal);
        Assert.Contains("Workout ended", page.Text, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Running figure\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Walking figure\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Incomplete", page.Text, StringComparison.Ordinal);
        MarkupAssert.NothingInline(page.Html);
        Assert.DoesNotContain(Latitude, host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task InsideTheWorkout_ThePhonesPointsGiveWay_AndOutsideTheyStay()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        (await browser.PostAsync("/account/context/enable")).EnsureSuccessStatusCode();
        await UploadRouteAsync(host, userId, phone);
        const string Inside = """{"location":{"latitude":0.0201,"longitude":0.002,"accuracyMeters":5,"source":"other"}}""";
        const string Outside = """{"location":{"latitude":0.0301,"longitude":0.002,"accuracyMeters":5,"source":"other"}}""";
        await UploadAsync(host, userId, phone, "location", "VitalStreamContextLocation", Inside, 5 * Minute, 5 * Minute);
        await UploadAsync(host, userId, phone, "location", "VitalStreamContextLocation", Outside, 50 * Minute, 50 * Minute);

        var page = await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

        Assert.DoesNotContain("data-latitude=\"0.0201\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("data-latitude=\"0.0301\"", page.Html, StringComparison.Ordinal);
        Assert.Contains("1 phone point hidden during the workout", page.Text, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Workout route, 00:00 to 00:30\"", page.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task WithoutTheRoutesGroupInTheAnchoredManifest_NoRouteIsRead()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        await UploadRouteAsync(host, userId, phone);
        await using (var writer = host.Contexts.For(userId))
        {
            await writer.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, (byte[]?)null));
        }

        var page = await browser.SubmitAsync("/context", "show-context", ("Day", "1970-01-01"));

        Assert.DoesNotContain("data-part=\"routes\"", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Workout started", page.Text, StringComparison.Ordinal);
    }

    // A route of 00:00 to 00:30 in two chunks, with its summary: points at 1, 10 and 20 minutes.
    private static async Task UploadRouteAsync(IdentityHost host, Guid userId, SyntheticPhone phone)
    {
        var series = Guid.NewGuid();
        string[] payloads =
        [
            """{"kind":"series","series":{"count":3,"chunks":2}}""",
            $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":0,"points":[[60,{{{Latitude}}},0.002,5,4],[600,0.013,0.002,5,4]]}}""",
            $$$"""{"kind":"seriesChunk","chunk":{"series":"{{{series}}}","index":1,"points":[[1200,0.014,0.002,5,4]]}}""",
        ];
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, [series, Guid.NewGuid(), Guid.NewGuid()], group: "routes", type: "HKWorkoutRouteTypeIdentifier", payload: i => payloads[i], span: (0, 30 * Minute));
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }

    private static async Task UploadAsync(IdentityHost host, Guid userId, SyntheticPhone phone, string group, string type, string payload, long startUs, long endUs)
    {
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()], group: group, type: type, payload: _ => payload, span: (startUs, endUs));
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }
}
