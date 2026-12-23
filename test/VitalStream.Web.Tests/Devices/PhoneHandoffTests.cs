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
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;
using static VitalStream.Web.Tests.Devices.RecoveryFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Moving the keys to a new phone: the pinned phone hands its sealed keys, signed with its upload key, to the account's
/// recovery device for the upload key from its QR code; the new phone takes over with the change 3 the old upload key
/// co-signed and the owner's proof of the recovery code. Not without the handoff, for another phone, with a forged
/// co-signature or a wrong code, with an earlier handoff, or while frozen.
/// </summary>
public sealed class PhoneHandoffTests
{
    internal const string HandoffPath = "/sync/v1/handoff";
    internal const string ChangePath = "/sync/v1/handoff/change";

    [PostgresFact]
    public async Task TheNewPhoneTakesOver_OnlyWithTheHandoff_TheCoSignature_AndTheOwnersCode()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: newPhone.DeviceId);
        var uploadKey = PhoneManifestVerifier.ReadUnchecked(change).Manifest.Phones[0].UploadPublicKey;
        var earlier = Guid.NewGuid();
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, earlier)), "no_handoff");

        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, earlier, newPhone.DeviceId, uploadKey, sign: false))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, earlier, newPhone.DeviceId, uploadKey))).StatusCode);
        var handoffId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, handoffId, newPhone.DeviceId, uploadKey))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moved.Phone.GetAsync(HandoffPath)).StatusCode);
        using (var fetched = await newPhone.GetAsync(HandoffPath))
        {
            Assert.Equal(handoffId, (await fetched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("handoffId").GetGuid());
        }

        // A change for the earlier handoff is not replayed against the newer one.
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, earlier)), "no_handoff");
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, Unsigned(change), handoffId)), "not_cosigned");
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, ForgedCoSignature(change), handoffId)), "BadCoSignature");
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId, RandomNumberGenerator.GetBytes(20))), "code");
        Assert.Equal(HttpStatusCode.Forbidden, (await moved.Phone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId))).StatusCode);
        await using (var before = host.Contexts.For(moved.UserId))
        {
            Assert.True(await before.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch));
        }

        Assert.Equal(HttpStatusCode.OK, (await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await newPhone.GetAsync(GrantsPath)).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.False(await context.PhoneKeySeals.AnyAsync(s => s.IsRecovery && s.KeyEpoch == moved.Change2.Manifest.KeyEpoch));
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.PhoneKeysHandedOver));
        Assert.True(await context.Notices.AnyAsync(n => n.Kind == NoticeKind.PhoneReplaced && n.DeviceId == newPhone.DeviceId));
    }

    [PostgresFact]
    public async Task AChangeForAnotherPhoneThanTheHandedOne_OrWhileFrozen_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: newPhone.DeviceId);
        var handoffId = Guid.NewGuid();
        var otherKey = RandomNumberGenerator.GetBytes(32);
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, handoffId, newPhone.DeviceId, otherKey))).StatusCode);
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId)), "not_handed_phone");

        var uploadKey = PhoneManifestVerifier.ReadUnchecked(change).Manifest.Phones[0].UploadPublicKey;
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, handoffId, newPhone.DeviceId, uploadKey))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await moved.Browser.PostAsync("/account/phone-keys/freeze", new { })).StatusCode);
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId)), "Frozen");
        Assert.Equal(HttpStatusCode.OK, (await moved.Phone.GetAsync(GrantsPath)).StatusCode);
    }

    [PostgresFact]
    public async Task ARecoveryProofDoesNotPassForAPhoneChange_AndAWaitingNewKitStopsTheMove()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var newPhone = await AddRecoveryDeviceAsync(host, moved);
        var change = Rotation(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, to: newPhone.DeviceId);
        var uploadKey = PhoneManifestVerifier.ReadUnchecked(change).Manifest.Phones[0].UploadPublicKey;
        var handoffId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await moved.Phone.SendAsync(HttpMethod.Post, HandoffPath, body: Handoff(host, moved, handoffId, newPhone.DeviceId, uploadKey))).StatusCode);

        // The proof of a recovery over the same change is not the proof of a phone change.
        var verifier = RecoveryVerifier.Derive(moved.Change2.RecoveryCode, moved.UserId, moved.Change2.RecoveryId);
        var withSeals = JsonSerializer.SerializeToElement(WithSeals(moved, change), JsonSerializerOptions.Web);
        var recoveryProof = new
        {
            handoffId, manifest = change, proof = RecoveryVerifier.Proof(verifier, moved.UserId, moved.Change2.RecoveryId, change),
            seals = withSeals.GetProperty("seals"), recovery = withSeals.GetProperty("recovery"),
        };
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: recoveryProof), "code");

        // A new kit without the code waits, and while it waits the phone does not move.
        var kit = JsonSerializer.SerializeToElement(Change4(host, moved, moved.Phone.DeviceId, moved.Change2.RecoveryCode), JsonSerializerOptions.Web);
        var withoutProof = new { manifest = kit.GetProperty("manifest"), seals = kit.GetProperty("seals"), recovery = kit.GetProperty("recovery") };
        Assert.Equal(HttpStatusCode.Accepted, (await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest/kit", body: withoutProof)).StatusCode);
        await AssertRefusedAsync(await newPhone.SendAsync(HttpMethod.Post, ChangePath, body: Body(moved, change, handoffId)), "kit_pending");
    }

    // The handoff the pinned phone sends, signed with its upload key (sign false: a signature of nobody's).
    internal static object Handoff(IdentityHost host, MovedWithClients moved, Guid handoffId, Guid to, byte[] toUploadKey, bool sign = true)
    {
        var (enc, ciphertext) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(200));
        var atMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        using var upload = SigningKeys.FromSeed(sign ? moved.Change2.UploadSeed : RandomNumberGenerator.GetBytes(32));
        var signature = SigningKeys.Algorithm.Sign(upload, PhoneHandoffSignature.Message(moved.UserId, handoffId, to, toUploadKey, enc, ciphertext, atMs));
        return new { handoffId, toDeviceId = to, toUploadKey, enc, ciphertext, atMs, signature };
    }

    // The change with its seals and the owner's proof of the recovery code (the moved account's, unless code is given).
    internal static object Body(MovedWithClients moved, byte[] change, Guid handoffId, byte[]? code = null)
    {
        var verifier = RecoveryVerifier.Derive(code ?? moved.Change2.RecoveryCode, moved.UserId, moved.Change2.RecoveryId);
        var proof = RecoveryVerifier.PhoneChangeProof(verifier, moved.UserId, moved.Change2.RecoveryId, handoffId, change);
        var withSeals = JsonSerializer.SerializeToElement(WithSeals(moved, change), JsonSerializerOptions.Web);
        return new { handoffId, manifest = change, proof, seals = withSeals.GetProperty("seals"), recovery = withSeals.GetProperty("recovery") };
    }

    private static byte[] Unsigned(byte[] change)
    {
        var (_, body, signature, _) = PhoneManifestCodec.Parse(change);
        return new CanonicalWriter().Add(body).Add(signature).ToArray();
    }

    private static byte[] ForgedCoSignature(byte[] change)
    {
        var (_, body, signature, _) = PhoneManifestCodec.Parse(change);
        using var stranger = SigningKeys.FromSeed(RandomNumberGenerator.GetBytes(32));
        var coSignature = SigningKeys.Algorithm.Sign(stranger, PhoneManifestVerifier.CoSignMessage(body));
        return new CanonicalWriter().Add(body).Add(signature).Add(coSignature).ToArray();
    }
}
