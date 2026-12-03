// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Web.Series;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Series;

/// <summary>Calls the series endpoint as the data page's script does, and uploads made-up samples for it.</summary>
internal static class SeriesCalls
{
    public const string TokenHeader = "X-CSRF-TOKEN";

    public static async Task UseTokenAsync(this Browser browser)
    {
        var page = await browser.OpenAsync("/data");
        browser.Headers[TokenHeader] = PageForms.Token(page.Html);
    }

    public static Task<HttpResponseMessage> SeriesAsync(
        this Browser browser, long? fromUs = null, long? beforeUs = null, string type = SyntheticBatch.StepType) =>
        browser.PostAsync(SeriesEndpoints.Path, new { type, fromUs, beforeUs });

    public static async Task<JsonElement> SeriesJsonAsync(
        this Browser browser, long? fromUs = null, long? beforeUs = null, string type = SyntheticBatch.StepType)
    {
        using var response = await browser.SeriesAsync(fromUs, beforeUs, type);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task UploadAsync(
        IdentityHost host,
        Guid userId,
        SyntheticPhone phone,
        int count,
        Func<int, string> payload,
        long firstUs = 0,
        (long StartUs, long EndUs)? span = null,
        string type = SyntheticBatch.StepType,
        string group = "activity")
    {
        var uuids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        var (batch, dataKey) = await SyntheticBatch.SealAsync(
            host, userId, uuids, group: group, type: type, payload: payload, span: span, firstUs: firstUs);
        using var owned = dataKey;
        await UploadTests.UploadAsync(phone, batch);
    }

    public static string Number(int value) => $$"""{"v":1,"value":{{value}},"unit":"count"}""";

    public static long[] Starts(this JsonElement view) =>
        [.. view.GetProperty("points").EnumerateArray().Select(p => p.GetProperty("startUs").GetInt64())];
}
