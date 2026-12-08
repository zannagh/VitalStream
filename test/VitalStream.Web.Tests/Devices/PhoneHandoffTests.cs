// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Moving the keys to a new phone: the pinned phone hands its sealed keys to the account's recovery device through the
/// server, which then sends the change 3 the pinned phone co-signed; not without the handoff, the co-signature, or while
/// frozen. Afterwards the new device is the phone and the old one is unpaired.
/// </summary>
public sealed class PhoneHandoffTests
{
    private const string HandoffPath = "/sync/v1/handoff";
    private const string ChangePath = "/sync/v1/handoff/change";

    [PostgresFact]
    public async Task ThePinnedPhoneHandsItsKeysToTheNewPhone_WhichTakesOverWithTheCoSignedChange()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var counter = moved.Change2.Manifest.Counter + 1;
        var change = Rotation(host, moved, counter, moved.Change2.Signed, to: newPhone.DeviceId);
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: WithSeals(moved, change)), "no_handoff");

        var (enc, ciphertext) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(200));
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: new { toDeviceId = Guid.NewGuid(), enc, ciphertext })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: new { toDeviceId = newPhone.DeviceId, enc, ciphertext })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moved.Phone.GetAsync(HandoffPath)).StatusCode);
        using (var fetched = await newPhone.GetAsync(HandoffPath))
        {
            var handed = await fetched.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ciphertext, handed.GetProperty("ciphertext").GetBytesFromBase64());
        }

        var (_, body, signature, _) = PhoneManifestCodec.Parse(change);
        var unsigned = new CanonicalWriter().Add(body).Add(signature).ToArray();
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: WithSeals(moved, unsigned)), "not_cosigned");
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Phone.SendAsync(HttpMethod.Post, ChangePath, body: WithSeals(moved, change))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: WithSeals(moved, change))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await newPhone.GetAsync(GrantsPath)).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.False(await context.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch));
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.PhoneKeysHandedOver));
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.PhoneReplaced && n.DeviceId == newPhone.DeviceId));
    }

    [PostgresFact]
    public async Task AFreezeStopsTheMoveToANewPhone()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: newPhone.DeviceId);
        Assert.Equal(HttpStatusCode.OK, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);
        var handoff = new { toDeviceId = newPhone.DeviceId, enc = new byte[32], ciphertext = new byte[64] };
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: handoff)).StatusCode);
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: WithSeals(moved, change)), "Frozen");
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
    }
}
