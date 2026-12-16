// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>GET /sync/v1/phone-manifest/chain</c>: older manifests, only on the chain that ends in the anchored head.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneManifestChainTests
{
    private const string Path = "/sync/v1/phone-manifest/chain";

    [PostgresFact]
    public async Task Chain_IsServedAfterACounter_OldestFirst_InPagesOf32()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        var run = chain.Run(34, Start(host));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, [.. run.Take(17)])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, [.. run.Skip(17).Take(15)])).StatusCode);
        host.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, run[32], run[33])).StatusCode);

        await AssertChainAsync(phone, 0, 34, [.. run.Take(32)]);
        await AssertChainAsync(phone, 32, 34, run[32], run[33]);
        await AssertChainAsync(phone, 33, 34, run[33]);
        await AssertChainAsync(phone, 34, 34);
        await AssertChainAsync(phone, 90, 34);
    }

    [PostgresFact]
    public async Task RowsOffTheChain_AreNeverServed_AndBreakOnlyTheWalkPastThem()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        using var rival = new SyntheticPhoneChain(userId);
        var start = Start(host);
        var run = chain.Run(3, start);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, [.. run])).StatusCode);

        // A database writer swaps the manifest at counter 2 for one of another chain, with a matching hash column.
        var swapped = rival.Next(rival.Genesis(start), 2, start + 1000);
        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.Where(r => r.Counter == 2)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Signed, swapped).SetProperty(r => r.Hash, SHA256.HashData(swapped)));
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync($"{Path}?after=0")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync($"{Path}?after=1")).StatusCode);
        await AssertChainAsync(phone, 2, 3, run[2]);

        // A missing row breaks the walk just the same.
        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.Where(r => r.Counter == 2).ExecuteDeleteAsync();
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync($"{Path}?after=1")).StatusCode);
        await AssertChainAsync(phone, 2, 3, run[2]);
    }

    [PostgresFact]
    public async Task NoManifestYet_GivesAnEmptyChain_AndOtherAccountsOrCountersAreRefused()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);

        await AssertChainAsync(phone, 0, 0);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.GetAsync($"{Path}?after=-1")).StatusCode);

        var (_, _, server) = await PairedAsync(host);
        Assert.Equal(HttpStatusCode.NotFound, (await server.GetAsync($"{Path}?after=0")).StatusCode);

        // The anchor holds a head the database no longer shows: never an empty chain.
        using var chain = new SyntheticPhoneChain(userId);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, chain.Genesis(Start(host)))).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, (byte[]?)null));
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync($"{Path}?after=0")).StatusCode);
    }

    internal static long Start(IdentityHost host) => host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000;

    internal static async Task AssertChainAsync(SyntheticPhone phone, long after, long head, params byte[][] expected)
    {
        var response = await phone.GetAsync($"{Path}?after={after}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(head, view.GetProperty("headCounter").GetInt64());
        var served = view.GetProperty("manifests").EnumerateArray().Select(m => m.GetBytesFromBase64()).ToList();
        Assert.Equal(expected.Length, served.Count);
        Assert.All(expected.Zip(served), pair => Assert.Equal(pair.First, pair.Second));
    }
}
