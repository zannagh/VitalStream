// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>A recovery device reads only the manifest chain, the recovery seal and notices; the owner's freeze stops key changes.</summary>
public sealed class PhoneRecoveryTests
{
    private const string Add = "/account/recovery-device";

    [PostgresFact]
    public async Task ARecoveryDevice_AddedAfterAFreshSignIn_ReadsOnlyTheManifestTheSealAndNotices_ForAWeek()
    {
        await using var host = IdentityHost.Start();
        var (_, serverKeyed, _, _) = await PairedWithPassphraseAsync(host);
        Assert.Equal(HttpStatusCode.NotFound, (await serverKeyed.PostAsync(Add, Body(RandomNumberGenerator.GetBytes(32)))).StatusCode);
        var moved = await MovedWithClientsAsync(host);
        var secret = RandomNumberGenerator.GetBytes(32);

        using var added = await moved.Browser.PostAsync(Add, Body(secret));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var recovery = SyntheticPhone.Forged(host, (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceId").GetGuid(), secret);
        Assert.Equal(HttpStatusCode.Conflict, (await moved.Browser.PostAsync(Add, Body(RandomNumberGenerator.GetBytes(32)))).StatusCode);

        using (var seal = await recovery.GetAsync("/sync/v1/recovery"))
        {
            var view = await seal.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(moved.Change2.Manifest.KeyEpoch, view.GetProperty("keyEpoch").GetInt64());
            Assert.Equal(moved.Change2.Manifest.IdentityPublicKey, view.GetProperty("identityPublicKey").GetBytesFromBase64());
            Assert.Equal(80, view.GetProperty("sealed").GetBytesFromBase64().Length);
            Assert.Equal(moved.Change2.Signed, view.GetProperty("manifest").GetBytesFromBase64());
            var seals = view.GetProperty("seals").EnumerateArray().ToList();
            var identity = Assert.Single(seals, s => s.GetProperty("target").GetString() == "identity");
            Assert.Equal(moved.Change2.Manifest.IdentityPublicKey, identity.GetProperty("publicKey").GetBytesFromBase64());
            Assert.All(seals, s => Assert.Equal(80, s.GetProperty("sealed").GetBytesFromBase64().Length));
            Assert.True(seals.Count > moved.Change2.Manifest.Groups.Count);
        }

        // The pinned phone may read it too (to check its own kit); any other device gets 403.
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync("/sync/v1/recovery")).StatusCode);

        var challenge = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        Assert.Equal(HttpStatusCode.OK, (await recovery.GetAsync($"/sync/v1/phone-manifest?challenge={challenge}")).StatusCode);
        using (var chain = await recovery.GetAsync("/sync/v1/phone-manifest/chain?after=0"))
        {
            var manifests = (await chain.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("manifests");
            Assert.Equal(moved.Change2.Signed, manifests[0].GetBytesFromBase64());
        }

        Assert.Equal(HttpStatusCode.OK, (await recovery.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recovery.GetAsync(GrantsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await recovery.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest", body: new { manifests = Array.Empty<byte[]>() })).StatusCode);
        await using (var context = host.Contexts.For(moved.UserId))
        {
            Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.RecoveryDeviceAdded));
        }

        host.Clock.Advance(RecoveryDevicePolicy.Lifetime + TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await recovery.GetAsync("/sync/v1/recovery")).StatusCode);
    }

    [PostgresFact]
    public async Task AFreeze_StopsAnIdentityChangeFor72Hours_ButNotAChange0_AndNeedsAFreshSignIn()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using (var frozen = await moved.Browser.PostAsync("/account/phone-keys/freeze", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, frozen.StatusCode);
        }

        // A change of identity key from any other device than the pinned phone is refused, frozen or not.
        using (var scope = host.Factory.Services.CreateScope())
        {
            var intake = scope.ServiceProvider.GetRequiredService<PhoneManifestIntake>();
            var stranger = await intake.AcceptAsync(moved.UserId, Guid.NewGuid(), [Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed)], CancellationToken.None);
            Assert.Equal(PhoneManifestIntake.NotThePhoneReason, stranger.Reason);
        }

        host.Clock.Advance(PendingFreshness);
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);
        var counter = moved.Change2.Manifest.Counter + 1;
        Assert.Equal(HttpStatusCode.Conflict, await RotateAsync(host, moved, counter, moved.Change2.Signed));
        var change0 = await ListAsync(host, moved);

        host.Clock.Advance(RecoveryDevicePolicy.Freeze);
        Assert.Equal(HttpStatusCode.OK, await RotateAsync(host, moved, counter + 1, change0));
    }

    // Just past the freshness a freeze or a recovery device needs.
    private static TimeSpan PendingFreshness => RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1);

    private static object Body(byte[] secret) => RecoveryFlows.Body(secret);
}
