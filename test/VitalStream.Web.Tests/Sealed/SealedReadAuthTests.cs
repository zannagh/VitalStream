// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Core.Tests;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Sealed.SealedReadFlows;

namespace VitalStream.Web.Tests.Sealed;

/// <summary>Every sealed read carries the grant's MAC: a session cookie alone reads nothing, not even whether a grant exists.</summary>
[Trait("Db", "Postgres")]
public sealed class SealedReadAuthTests
{
    private const string Types = "/account/sealed/types";

    [PostgresFact]
    public async Task CookieAlone_OrABadMac_OrAStaleTime_ReadsNothing()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;

        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Browser.GetAsync(Types)).StatusCode);
        reader.Browser.Headers["X-VS-Grant"] = reader.GrantId.ToString();
        Assert.Equal(HttpStatusCode.BadRequest, (await reader.Browser.GetAsync(Types)).StatusCode);
        reader.Browser.Headers.Remove("X-VS-Grant");

        var forged = await GetAsync(reader with { AuthKey = new byte[32] }, Types);
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
        Assert.Equal("forget", Assert.Single(forged.Headers.GetValues("X-VS-Reader")));
        foreach (var skew in new[] { -120_001L, 120_001L })
        {
            var stale = await GetAsync(reader, Types, skewMs: skew);
            var serverTime = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
            Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
            Assert.Equal(serverTime.ToString(System.Globalization.CultureInfo.InvariantCulture), Assert.Single(stale.Headers.GetValues("X-VS-Server-Time")));
            Assert.Equal(serverTime, (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("serverTimeMs").GetInt64());
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(reader, Types, skewMs: -119_000)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(reader, Types)).StatusCode);
    }

    [PostgresFact]
    public async Task RefusedChecks_UseUpTheSessionsBudget()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;
        var forged = reader with { AuthKey = new byte[32] };

        for (var i = 0; i < IdentityLimiters.BrowserGrantFailuresPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(forged, Types)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetAsync(reader, Types)).StatusCode);
    }

    [PostgresFact]
    public async Task AWrongClock_IsNotCountedAgainstTheBudget()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host);
        using var chain = reader.Chain;

        for (var i = 0; i <= IdentityLimiters.BrowserGrantFailuresPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(reader, Types, skewMs: 600_000)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await GetAsync(reader, Types)).StatusCode);
    }

    [PostgresFact]
    public async Task ExpiredReader_TheManifestStillLists_StaysWithItsLastUse()
    {
        await using var host = IdentityHost.Start();
        var reader = await GrantedAsync(host, lifetime: TimeSpan.FromHours(1));
        using var chain = reader.Chain;
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(reader, Types)).StatusCode);

        host.Clock.Advance(TimeSpan.FromHours(2));

        var listed = await (await reader.Phone.GetAsync(PhoneGrants)).Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(listed.EnumerateArray());
        Assert.NotEqual(JsonValueKind.Null, row.GetProperty("lastUsedAt").ValueKind);
    }
}
