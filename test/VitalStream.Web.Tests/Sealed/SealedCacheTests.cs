// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;

namespace VitalStream.Web.Tests.Sealed;

/// <summary>
/// The owner's setting that lets a browser reader keep a sealed cache, and the change feed served only then
/// (docs/web-reading.md).
/// </summary>
[Trait("Db", "Postgres")]
public sealed class SealedCacheTests
{
    private const string Steps = "HKQuantityTypeIdentifierStepCount";

    [PostgresFact]
    public async Task ChangeFeed_IsServed_OnlyWhileTheOwnerLetsTheReaderKeepACache()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;
        await SealedReadFlows.SeedAsync(host, reader, Steps, 2);

        Assert.False((await GrantAsync(reader)).GetProperty("cache").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader, "/account/sealed/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader, "/account/sealed/changes/start")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(reader, true)).StatusCode);
        Assert.True((await GrantAsync(reader)).GetProperty("cache").GetBoolean());
        var list = await (await reader.Browser.GetAsync(Readers)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(Assert.Single(list.EnumerateArray()).GetProperty("cacheOn").GetBoolean());

        // The start skips what came before; a change after it comes in the feed, in the API's shape.
        var start = await (await SealedReadFlows.GetAsync(reader, "/account/sealed/changes/start")).Content.ReadFromJsonAsync<JsonElement>();
        var cursor = Uri.EscapeDataString(start.GetProperty("cursor").GetString()!);
        var none = await (await SealedReadFlows.GetAsync(reader, $"/account/sealed/changes?cursor={cursor}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(none.GetProperty("records").EnumerateArray());
        await SealedReadFlows.SeedAsync(host, reader, Steps, 1);
        var changes = await (await SealedReadFlows.GetAsync(reader, $"/account/sealed/changes?cursor={cursor}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Single(changes.GetProperty("records").EnumerateArray());
        Assert.Equal(reader.GrantId, changes.GetProperty("keys").GetProperty("credentialId").GetGuid());
        Assert.False(changes.GetProperty("hasMore").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(reader, false)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SealedReadFlows.GetAsync(reader, $"/account/sealed/changes?cursor={cursor}")).StatusCode);
    }

    [PostgresFact]
    public async Task Setting_NeedsAFreshSession_AndARunningReader()
    {
        await using var host = IdentityHost.Start();
        var reader = await SealedReadFlows.GrantedAsync(host);
        using var chain = reader.Chain;

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Browser.PutAsync($"{Readers}/{reader.GrantId}/cache", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.Browser.PutAsync($"{Readers}/{Guid.NewGuid()}/cache", new { on = true })).StatusCode);

        // Stopped from the web: there is nothing to turn on.
        Assert.Equal(HttpStatusCode.NoContent, (await reader.Browser.DeleteAsync($"{Readers}/{reader.GrantId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(reader, true)).StatusCode);

        // A sign-in older than 12 hours: the session itself has ended by then (its lifetime is the same), so 401.
        host.Clock.Advance(TimeSpan.FromHours(13));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAsync(reader, true)).StatusCode);
    }

    private static Task<HttpResponseMessage> SetAsync(GrantedReader reader, bool on) =>
        reader.Browser.PutAsync($"{Readers}/{reader.GrantId}/cache", new { on });

    private static async Task<JsonElement> GrantAsync(GrantedReader reader) =>
        await (await SealedReadFlows.GetAsync(reader, "/account/sealed/grant")).Content.ReadFromJsonAsync<JsonElement>();
}
