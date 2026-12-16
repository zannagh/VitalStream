// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>POST /sync/v1/phone-manifest</c> with time corrections: future-dated manifests only with their correction.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneCorrectionIntakeTests
{
    private const string Path = "/sync/v1/phone-manifest";

    private static readonly long Day = (long)TimeSpan.FromDays(1).TotalMilliseconds;

    [PostgresFact]
    public async Task FutureManifests_AreTakenOnlyWithTheirCorrection_AsOneRun()
    {
        await using var host = IdentityHost.Start();
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, now - 60_000);
        using var chain = owned;
        var genesis = chain.Genesis(now - 60_000);
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);
        var future = chain.Next(genesis, 2, now + (2 * Day));
        var later = chain.Next(future, 3, now + (2 * Day) + 1000);
        var correction = chain.Correction(later, 4, now);

        await AssertRefusedAsync(await PostAsync(phone, future), "ClockAhead");
        await AssertRefusedAsync(await PostAsync(phone, future, later), "ClockAhead");
        await AssertHeadAsync(await PostAsync(phone, genesis, future, later, correction), 4, correction);
        await AssertHeadAsync(await PostAsync(phone, future, later, correction), 4, correction);

        var view = await (await phone.GetAsync(ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(correction, view.GetProperty("manifest").GetBytesFromBase64());
        await using var context = host.Contexts.For(userId);
        Assert.Equal([1L, 2L, 3L, 4L], await context.PhoneManifests.OrderBy(r => r.Counter).Select(r => r.Counter).ToListAsync());
    }

    [PostgresFact]
    public async Task FutureGenesis_IsTakenWithItsCorrection()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var genesis = chain.Genesis(now + (2 * Day));
        var correction = chain.Correction(genesis, 2, now);

        await AssertRefusedAsync(await PostAsync(phone, genesis), "ClockAhead");
        await AssertHeadAsync(await PostAsync(phone, genesis, correction), 2, correction);
    }

    [PostgresFact]
    public async Task CorrectionRun_FollowedByAGoodManifest_IsTakenInOneRequest()
    {
        await using var host = IdentityHost.Start();
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, now - 60_000);
        using var chain = owned;
        var genesis = chain.Genesis(now - 60_000);
        var future = chain.Next(genesis, 2, now + (2 * Day));
        var correction = chain.Correction(future, 3, now);
        var good = chain.Next(correction, 4, now + 1000);

        // Manifests on time go to the server alone first; the phone corrects only future-dated ones.
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);

        await AssertHeadAsync(await PostAsync(phone, future, correction, good), 4, good);
        Assert.Equal(4, await CountAsync(host, userId));
    }

    [PostgresFact]
    public async Task TwoCorrectionRuns_InOneRequest_AreEachCheckedAsAWhole_AndAFailingPartStoresNothing()
    {
        await using var host = IdentityHost.Start();
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, now - 60_000);
        using var chain = owned;
        var genesis = chain.Genesis(now - 60_000);
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);
        var first = chain.Next(genesis, 2, now + (2 * Day));
        var firstCorrection = chain.Correction(first, 3, now);
        var second = chain.Next(firstCorrection, 4, now + (3 * Day));

        // The second correction is dated before the first one: its run fails, and the first run is not stored either.
        await AssertRefusedAsync(await PostAsync(phone, first, firstCorrection, second, chain.Correction(second, 5, now - 1000)), "BadCorrection");
        Assert.Equal(1, await CountAsync(host, userId));

        var secondCorrection = chain.Correction(second, 5, now + 1000);
        await AssertHeadAsync(await PostAsync(phone, first, firstCorrection, second, secondCorrection), 5, secondCorrection);
        Assert.Equal(5, await CountAsync(host, userId));
    }

    [PostgresFact]
    public async Task RunOfTheLongestLength_StartingWithTheGenesis_IsTaken()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var run = chain.Run(16, now + (2 * Day));
        run.Add(chain.Correction(run[^1], 17, now));

        await AssertHeadAsync(await PostAsync(phone, [.. run]), 17, run[^1]);
        Assert.Equal(17, await CountAsync(host, userId));
    }

    [PostgresFact]
    public async Task DailyLimit_CountsEveryManifestOfARun()
    {
        await using var host = IdentityHost.Start();
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, now - 60_000);
        using var chain = owned;
        var start = chain.Run(17, now - 60_000);
        await AssertHeadAsync(await PostAsync(phone, [.. start]), 17, start[^1]);
        var run = new List<byte[]>();
        for (var counter = 18; counter <= 32; counter++)
        {
            run.Add(chain.Next(run.Count == 0 ? start[^1] : run[^1], counter, now + (2 * Day) + (counter * 1000)));
        }

        run.Add(chain.Correction(run[^1], 33, now));

        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(phone, [.. run])).StatusCode);
        Assert.Equal(17, await CountAsync(host, userId));
        host.Clock.Advance(TimeSpan.FromDays(1));
        await AssertHeadAsync(await PostAsync(phone, [.. run]), 33, run[^1]);
    }

    private static async Task<int> CountAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.PhoneManifests.CountAsync();
    }

    private static Task<HttpResponseMessage> PostAsync(SyntheticPhone phone, params byte[][] manifests) =>
        phone.SendAsync(HttpMethod.Post, Path, body: new { manifests });

    private static async Task AssertHeadAsync(HttpResponseMessage response, long counter, byte[] head)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var receipt = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(counter, receipt.GetProperty("counter").GetInt64());
        Assert.Equal(SHA256.HashData(head), receipt.GetProperty("hash").GetBytesFromBase64());
    }

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string reason)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
    }
}
