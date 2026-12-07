// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// <c>GET /sync/v1/phone-move/samples</c>: what the phone opens before it moves, only for the phone the keys went to.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneMoveTestReadTests
{
    [PostgresFact]
    public async Task HandedOffPhone_GetsOneStoredRecordPerListedGroupEpoch_AndNoOtherCallerGetsAny()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var sample = await AddRowAsync(host, userId, phone.DeviceId, Core.Entities.TypeGroup.Activity);
        await AddLocationRowAsync(host, userId, phone.DeviceId);
        var (moveId, code) = await StartRefusedForContextAsync(host, userId, browser);

        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync($"/sync/v1/phone-move/samples?moveId={moveId}")).StatusCode);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        Assert.Equal(HttpStatusCode.OK, (await HandOffAsync(phone, moveId, code, oneTime)).StatusCode);

        using var answer = await phone.GetAsync($"/sync/v1/phone-move/samples?moveId={moveId}");
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var records = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("records").EnumerateArray().ToList();
        var record = Assert.Single(records);
        Assert.Equal(sample, record.GetProperty("uuid").GetGuid());
        Assert.Equal("activity", record.GetProperty("group").GetString());
        Assert.Equal(1, record.GetProperty("groupEpoch").GetInt32());
        Assert.Equal(32, record.GetProperty("enc").GetBytesFromBase64().Length);
        using var unknown = await phone.GetAsync($"/sync/v1/phone-move/samples?moveId={Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // Location rows with context data off stop the start, so the test takes them away again before it starts.
    private static async Task<(Guid MoveId, byte[] Code)> StartRefusedForContextAsync(
        IdentityHost host,
        Guid userId,
        Browser browser)
    {
        await AssertRefusedAsync(await browser.PostAsync(Start, new { confirm = "move my keys to my phone" }), "ContextRows");
        await using (var context = host.Contexts.For(userId))
        {
            context.Samples.RemoveRange(context.Samples.Where(s => s.Group == Core.Entities.TypeGroup.Location));
            await context.SaveChangesAsync();
        }

        return await StartAsync(browser);
    }
}
