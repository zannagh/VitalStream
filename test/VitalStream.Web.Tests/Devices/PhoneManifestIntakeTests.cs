// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>POST /sync/v1/phone-manifest</c>: phone-signed manifests checked, stored and anchored.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneManifestIntakeTests
{
    private const string Path = "/sync/v1/phone-manifest";

    [PostgresFact]
    public async Task Chain_IsTakenInOrder_ResentBytesAreConfirmedAgain_AndTheGetServesTheHeadAsFresh()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        var run = chain.Run(3, Start(host));

        await AssertHeadAsync(await PostAsync(phone, run[0]), 1, run[0]);
        await AssertHeadAsync(await PostAsync(phone, run[0]), 1, run[0]);
        await AssertHeadAsync(await PostAsync(phone, run[0], run[1], run[2]), 3, run[2]);
        await AssertHeadAsync(await PostAsync(phone, run[1], run[2], run[2]), 3, run[2]);

        var view = await (await phone.GetAsync(ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        var head = view.GetProperty("manifest").GetBytesFromBase64();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        Assert.Equal(run[2], head);
        Assert.True(SyncFreshness.Verify(
            instance.QueueSigningPublicKey,
            userId,
            head,
            view.GetProperty("issuedAtMs").GetInt64(),
            view.GetProperty("signature").GetBytesFromBase64(),
            host.Clock.GetUtcNow(),
            TimeSpan.FromMinutes(5)));
        await using var context = host.Contexts.For(userId);
        Assert.Equal([1L, 2L, 3L], await context.PhoneManifests.OrderBy(r => r.Counter).Select(r => r.Counter).ToListAsync());
    }

    [PostgresFact]
    public async Task SecondGenesis_OtherContentAtACounter_AndAGap_AreRefused_AndNothingOfTheRequestIsStored()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        using var rival = new SyntheticPhoneChain(userId);
        var start = Start(host);
        var run = chain.Run(2, start);
        await AssertHeadAsync(await PostAsync(phone, run[0], run[1]), 2, run[1]);

        await AssertRefusedAsync(await PostAsync(phone, rival.Genesis(start)), "Rollback");
        await AssertRefusedAsync(await PostAsync(phone, chain.Next(run[0], 2, start + 500)), "Rollback");
        var third = chain.Next(run[1], 3, start + 2000);
        await AssertRefusedAsync(await PostAsync(phone, third, chain.Next(third, 5, start + 3000)), "Gap");

        await using var context = host.Contexts.For(userId);
        Assert.Equal(2, await context.PhoneManifests.CountAsync());
    }

    [PostgresFact]
    public async Task RequestsAreCapped_AndAnAccountAddsAtMost32ADay()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        var run = chain.Run(33, Start(host));

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(phone)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(phone, [.. run.Take(18)])).StatusCode);
        await AssertHeadAsync(await PostAsync(phone, [.. run.Take(17)]), 17, run[16]);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(phone, [.. run.Skip(17)])).StatusCode);
        await AssertHeadAsync(await PostAsync(phone, [.. run.Skip(17).Take(15)]), 32, run[31]);

        host.Clock.Advance(TimeSpan.FromDays(1));
        await AssertHeadAsync(await PostAsync(phone, run[32]), 33, run[32]);
    }

    [PostgresFact]
    public async Task OtherAccounts_GetNotFound_OrHandover()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var genesis = chain.Genesis(Start(host));

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(phone, genesis)).StatusCode);
        await SetAuthorityAsync(host, userId, KeyAuthority.Phone);
        await AssertRefusedAsync(await PostAsync(phone, genesis), PhoneIntakeResult.HandoverReason);

        // No manifest, but the anchor holds one and saw no reset: no genesis is taken.
        await ClearKeysAsync(host, userId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(phone, genesis)).StatusCode);
    }

    [PostgresFact]
    public async Task ChainOrPinPutBackInTheDatabase_IsNeitherBuiltOnNorServed()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        var run = chain.Run(3, Start(host));
        await AssertHeadAsync(await PostAsync(phone, run[0], run[1]), 2, run[1]);
        var pinAtTwo = await PinAsync(host, userId);
        await AssertHeadAsync(await PostAsync(phone, run[2]), 3, run[2]);

        await using (var context = host.Contexts.For(userId))
        {
            await context.PhoneManifests.Where(r => r.Counter == 3).ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, pinAtTwo));
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(phone, run[2])).StatusCode);
    }

    [PostgresFact]
    public async Task InterruptedGenesis_IsTakenWhenTheSameBytesAreSentAgain_AndNoOtherGenesisIs()
    {
        await using var host = IdentityHost.Start();
        var (userId, phone) = await WithoutManifestAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        using var rival = new SyntheticPhoneChain(userId);
        var start = Start(host);
        var genesis = chain.Genesis(start);

        // What a first request leaves when its commit fails after the anchor recorded the genesis: the proposal only.
        var pin = PhoneManifestPinCodec.Encode(PhoneManifestVerifier.VerifyGenesis(genesis, userId, host.Clock.GetUtcNow()).Pin!);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        anchors.ProposePhone(userId, new PhoneAnchor(1, SHA256.HashData(genesis), SHA256.HashData(pin)), null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync(ManifestRead)).StatusCode);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(phone, rival.Genesis(start))).StatusCode);
        await AssertHeadAsync(await PostAsync(phone, genesis), 1, genesis);
        await AssertHeadAsync(await PostAsync(phone, genesis, chain.Next(genesis, 2, start + 1000)), 2, chain.Next(genesis, 2, start + 1000));
    }

    private static long Start(IdentityHost host) => host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 60_000;

    private static Task<HttpResponseMessage> PostAsync(SyntheticPhone phone, params byte[][] manifests) =>
        phone.SendAsync(HttpMethod.Post, Path, body: new { manifests });

    private static async Task<byte[]?> PinAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.Select(u => u.PhonePin).SingleAsync();
    }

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
