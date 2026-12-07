// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// <c>GET /sync/v1/phone-move/samples</c>: every listed group epoch that holds data and one record of each, only for the
/// phone the keys went to, only while the move waits and the account holds server keys.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneMoveTestReadTests
{
    [PostgresFact]
    public async Task HandedOffPhone_GetsEveryListedEpochWithData_AndNoOtherPhoneOrAccountGetsAny()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var sample = await AddRowAsync(host, userId, phone.DeviceId, TypeGroup.Activity);
        var (moveId, code) = await StartAsync(browser);
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, moveId)).StatusCode);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        Assert.Equal(HttpStatusCode.OK, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);

        using var answer = await SamplesAsync(phone, moveId);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var body = await answer.Content.ReadFromJsonAsync<JsonElement>();
        var epoch = Assert.Single(body.GetProperty("epochs").EnumerateArray().ToList());
        Assert.Equal(("activity", 1), (epoch.GetProperty("group").GetString(), epoch.GetProperty("groupEpoch").GetInt32()));
        var record = Assert.Single(body.GetProperty("records").EnumerateArray().ToList());
        Assert.Equal(sample, record.GetProperty("uuid").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, Guid.NewGuid())).StatusCode);

        // Another phone of the same account, and a phone of another account, get nothing for this move.
        var second = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(second, moveId)).StatusCode);
        var (_, _, stranger) = await PairedAsync(host);
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(stranger, moveId)).StatusCode);
    }

    [PostgresFact]
    public async Task AfterCancelOrPastItsEnd_TheMoveGivesNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);

        var (cancelled, code) = await StartAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await HandOffAsync(phone, cancelled, code, oneTime)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync(Start)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, cancelled)).StatusCode);

        var (late, lateCode) = await StartAsync(browser);
        Assert.Equal(HttpStatusCode.OK, (await HandOffAsync(phone, late, lateCode, oneTime)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SamplesAsync(phone, late)).StatusCode);
        host.Clock.Advance(PendingPhoneMoves.MoveLifetime + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, late)).StatusCode);
    }

    [PostgresFact]
    public async Task AfterTheSwitchToPhoneKeys_TheMoveGivesNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);

        // The account holds phone keys in the database before the move is done: nothing is served.
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Phone));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, moveId)).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Server));
        }

        var change2 = Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using var done = await phone.SendAsync(HttpMethod.Post, Complete, body: change2);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SamplesAsync(phone, moveId)).StatusCode);
    }

    private static Task<HttpResponseMessage> SamplesAsync(SyntheticPhone phone, Guid moveId) =>
        phone.GetAsync($"/sync/v1/phone-move/samples?moveId={moveId}");
}
