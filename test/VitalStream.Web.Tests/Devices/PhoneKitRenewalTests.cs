// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A lost recovery kit: the pinned phone's change 4 with the new epoch's seals is taken in one transaction, under the
/// intake's rules (refused while frozen, nothing stored when the seals do not fit), and deletes the old recovery seals.
/// </summary>
public sealed class PhoneKitRenewalTests
{
    private const string KitPath = "/sync/v1/phone-manifest/kit";

    [PostgresFact]
    public async Task ThePhonesNewKit_ReplacesTheKeys_AndTheOldRecoverySeal_ButNotWhileFrozenOrWithSealsThatDoNotFit()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var oldEpoch = moved.Change2.Manifest.KeyEpoch;
        var renewal = JsonSerializer.SerializeToElement(Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode), JsonSerializerOptions.Web);
        var unfitting = new
        {
            manifest = renewal.GetProperty("manifest").GetBytesFromBase64(), seals = Array.Empty<object>(),
            recovery = renewal.GetProperty("recovery"),
        };
        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: unfitting), "seals");

        Assert.Equal(HttpStatusCode.OK, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);
        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: renewal), "Frozen");
        await using (var before = host.Contexts.For(moved.UserId))
        {
            Assert.False(await before.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == oldEpoch + 1));
        }

        host.Clock.Advance(TimeSpan.FromHours(73));
        using (var accepted = await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: renewal))
        {
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            Assert.Equal(moved.Change2.Manifest.Counter + 1, (await accepted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("counter").GetInt64());
        }

        await using var after = host.Contexts.For(moved.UserId);
        Assert.False(await after.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == oldEpoch));
        Assert.True(await after.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == oldEpoch + 1));
        Assert.True(await after.PhoneKeySeals.AnyAsync(s => !s.IsRecovery && s.Target == "identity" && s.KeyEpoch == oldEpoch + 1));
        Assert.True(await after.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryKitRenewed));
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
    }

    [PostgresFact]
    public async Task AChangeOfKeys_NeverGoesThroughThePlainIntake_NorFromAnotherDevice_NorIntoASealedEpoch()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var renewal = JsonSerializer.SerializeToElement(Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode), JsonSerializerOptions.Web);
        byte[][] manifests = [renewal.GetProperty("manifest").GetBytesFromBase64()];
        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest", body: new { manifests }), "KeyEpoch");

        var recovery = await AddRecoveryDeviceAsync(host, moved);
        Assert.Equal(HttpStatusCode.Forbidden, (await recovery.SendAsync(HttpMethod.Post, KitPath, body: renewal)).StatusCode);

        await using (var context = host.Contexts.For(moved.UserId))
        {
            context.PhoneKeySeals.Add(new PhoneKeySealRow
            {
                UserId = moved.UserId, Id = Guid.NewGuid(), KeyEpoch = moved.Change2.Manifest.KeyEpoch + 1, Target = "identity",
                PublicKey = new byte[32], Sealed = new byte[80],
            });
            await context.SaveChangesAsync();
        }

        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: renewal), "seals");
        await using var after = host.Contexts.For(moved.UserId);
        Assert.Equal(moved.Change2.Manifest.Counter, await after.PhoneManifests.MaxAsync(r => r.Counter));
    }

    [PostgresFact]
    public async Task AWaitingRecoveryGoesFirst_TheNewKitIsRefusedUntilThePhoneCancelsIt()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var recovery = await AddRecoveryDeviceAsync(host, moved);
        var change4 = Change4(host, moved, recovery.DeviceId, moved.Change2.RecoveryCode);
        Assert.Equal(HttpStatusCode.OK, (await recovery.SendAsync(HttpMethod.Post, RecoveryPath, body: change4)).StatusCode);

        var renewal = Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode);
        await AssertRefusedAsync(await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: renewal), "recovery_waiting");
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Delete, RecoveryPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.SendAsync(HttpMethod.Post, KitPath, body: renewal)).StatusCode);
    }
}
