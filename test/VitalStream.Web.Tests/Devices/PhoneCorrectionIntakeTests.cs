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
        var (userId, phone) = await WithoutManifestAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var genesis = chain.Genesis(now - 60_000);
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);
        var future = chain.Next(genesis, 2, now + (2 * Day));
        var later = chain.Next(future, 3, now + (2 * Day) + 1000);
        var correction = chain.Correction(later, 4, now);

        await AssertRefusedAsync(await PostAsync(phone, future), "ClockAhead");
        await AssertRefusedAsync(await PostAsync(phone, future, later), "ClockAhead");
        await AssertHeadAsync(await PostAsync(phone, genesis, future, later, correction), 4, correction);
        await AssertHeadAsync(await PostAsync(phone, future, later, correction), 4, correction);

        var view = await (await phone.GetAsync(Path)).Content.ReadFromJsonAsync<JsonElement>();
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
    public async Task CorrectionOfNothingFuture_OrNotLast_IsRefused_AndNothingIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var genesis = chain.Genesis(now - 60_000);
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);
        var next = chain.Next(genesis, 2, now - 30_000);
        var correction = chain.Correction(next, 3, now - 20_000);

        await AssertRefusedAsync(await PostAsync(phone, next, correction), "BadCorrection");
        await AssertRefusedAsync(await PostAsync(phone, next, correction, chain.Next(correction, 4, now)), "BadCorrection");

        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.PhoneManifests.CountAsync());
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
