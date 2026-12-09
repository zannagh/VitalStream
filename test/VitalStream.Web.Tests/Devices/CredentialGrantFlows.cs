// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The phone's re-approval of API readers and webhooks after the move: grants it signs, lists and sends.</summary>
internal static class CredentialGrantFlows
{
    public const string GrantsPath = "/sync/v1/credential-grants";

    /// <summary>
    /// An account with a reader of vitals and a webhook of vitals, moved to phone keys; <paramref name="beforeMove"/> runs
    /// once both exist (with the account, its phone and the webhook's id).
    /// </summary>
    public static async Task<MovedWithClients> MovedWithClientsAsync(
        IdentityHost host, Func<Guid, SyntheticPhone, Guid, Task>? beforeMove = null)
    {
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var (readerId, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["vitals"]));
        var (hookId, secret) = await WebhookFlows.CreatedAsync(browser);
        Assert.Equal(HttpStatusCode.NotFound, (await phone.GetAsync(GrantsPath)).StatusCode);
        if (beforeMove is not null)
        {
            await beforeMove(userId, phone, hookId);
        }

        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        var change2 = SignedChange2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using var done = await phone.SendAsync(HttpMethod.Post, Complete, body: change2.Body);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        return new MovedWithClients(userId, browser, phone, readerId, hookId, WebhookFlows.CredentialId(secret), change2);
    }

    /// <summary>A grant of the moved account's vitals group to <paramref name="credentialId"/>, for <paramref name="days"/> days.</summary>
    public static byte[] Grant(
        MovedWithClients moved, Guid credentialId, DateTimeOffset now, byte[]? receiver = null, int days = 30, string access = "read")
    {
        var manifest = moved.Change2.Manifest;
        var vitals = manifest.Groups.Single(g => g.Group == "vitals");
        var grant = new CredentialGrant(
            moved.UserId, Guid.NewGuid(), manifest.KeyEpoch, [.. receiver ?? ReceiverKey.Shared.PublicBytes],
            [new GrantGroup("vitals", vitals.GroupEpoch)], credentialId, now.ToUnixTimeMilliseconds(), now.AddDays(days).ToUnixTimeMilliseconds(), access);
        using var identity = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        return BrowserGrantSigner.Sign(grant, identity);
    }

    /// <summary>The upload for <paramref name="grant"/>: one wrap of a made-up group key, of <paramref name="group"/>.</summary>
    public static object Upload(MovedWithClients moved, Guid credentialId, byte[] grant, string group = "vitals")
    {
        var manifest = moved.Change2.Manifest;
        var epoch = manifest.Groups.Single(g => g.Group == "vitals").GroupEpoch;
        using var groupKey = Key.Create(
            KeyAgreementAlgorithm.X25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
        var wrapId = Guid.NewGuid();
        var header = new WrapHeader(moved.UserId, wrapId, manifest.KeyEpoch);
        var sealedKey = ReceiverWraps.Seal(groupKey, ReceiverKey.Shared.PublicBytes, header, credentialId, group, epoch);
        var wrap = new { wrapId, group, groupEpoch = epoch, enc = sealedKey.EncapsulatedKey, ciphertext = sealedKey.Ciphertext };
        return new { credentialId, grant, wraps = new[] { wrap } };
    }

    public static Task<HttpResponseMessage> PostAsync(MovedWithClients moved, object upload) =>
        moved.Phone.SendAsync(HttpMethod.Post, GrantsPath, body: upload);

    /// <summary>
    /// Sends a change 3 at <paramref name="counter"/> after <paramref name="previous"/>: a new identity key at the next key
    /// epoch, co-signed by the pinned phone's upload key, as a routine rotation is.
    /// </summary>
    public static async Task<HttpStatusCode> RotateAsync(IdentityHost host, MovedWithClients moved, long counter, byte[] previous)
    {
        // A change of keys goes with its seals, through the new-kit endpoint; the plain intake refuses it.
        var rotation = Rotation(host, moved, counter, previous);
        var withSeals = JsonSerializer.SerializeToElement(WithSeals(moved, rotation), JsonSerializerOptions.Web);
        var verifier = RecoveryVerifier.Derive(moved.Change2.RecoveryCode, moved.UserId, moved.Change2.RecoveryId);
        var body = new
        {
            manifest = rotation, seals = withSeals.GetProperty("seals"), recovery = withSeals.GetProperty("recovery"),
            proof = RecoveryVerifier.Proof(verifier, moved.UserId, moved.Change2.RecoveryId, rotation),
        };
        using var sent = await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest/kit", body: body);
        return sent.StatusCode;
    }

    /// <summary>A change of keys with seals that fit it and a new recovery seal, as the kit and handoff endpoints take it.</summary>
    public static object WithSeals(MovedWithClients moved, byte[] change)
    {
        var (next, _, _, _) = PhoneManifestCodec.Parse(change);
        var seals = next.Groups.Select(g => PhoneMoveFlows.Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .Prepend(PhoneMoveFlows.Seal("identity", 0, next.IdentityPublicKey)).ToList();
        return new { manifest = change, seals, recovery = RecoveryFlows.NewRecovery(moved.UserId) };
    }

    /// <summary>
    /// The change 3 that <see cref="RotateAsync"/> sends, as signed and co-signed bytes; with <paramref name="to"/>, the change
    /// that moves the keys to that phone.
    /// </summary>
    public static byte[] Rotation(IdentityHost host, MovedWithClients moved, long counter, byte[] previous, Guid? to = null)
    {
        var manifest = moved.Change2.Manifest;
        using var oldIdentity = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        using var newIdentity = SigningKeys.FromSeed(RandomNumberGenerator.GetBytes(32));

        // A new identity key comes with new phone keys and new group keys, each group one epoch up: none may be used before.
        using var newUpload = SigningKeys.FromSeed(RandomNumberGenerator.GetBytes(32));
        var phoneId = to ?? manifest.SigningPhoneId;
        var phone = new ManifestPhone(phoneId, X25519(), SigningKeys.PublicKeyBytes(newUpload));
        var next = manifest with
        {
            KeyEpoch = manifest.KeyEpoch + 1, Counter = counter, SignedAtMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), SigningPhoneId = phoneId,
            PreviousHash = SHA256.HashData(previous), Change = KeyChange.Rotation, IdentityPublicKey = SigningKeys.PublicKeyBytes(newIdentity),
            PreviousIdentityPublicKey = [], PreviousIdentitySignature = [], Grants = [], Phones = [phone],
            Groups = [.. manifest.Groups.Select(g => new ManifestGroupKey(g.Group, g.GroupEpoch + 1, X25519()))],
        };
        var (_, body, signature, _) = PhoneManifestCodec.Parse(PhoneManifestSigner.Sign(next, newIdentity, oldIdentity));
        using var upload = SigningKeys.FromSeed(moved.Change2.UploadSeed);
        var coSignature = SigningKeys.Algorithm.Sign(upload, PhoneManifestVerifier.CoSignMessage(body));
        return new CanonicalWriter().Add(body).Add(signature).Add(coSignature).ToArray();
    }

    /// <summary>Sends the change 0 after the change 2, listing <paramref name="grants"/>.</summary>
    public static Task<byte[]> ListAsync(IdentityHost host, MovedWithClients moved, params byte[][] grants) =>
        ListAfterAsync(host, moved, moved.Change2.Manifest.Counter + 1, moved.Change2.Signed, grants);

    /// <summary>Sends the change 0 at <paramref name="counter"/> after <paramref name="previous"/>, listing <paramref name="grants"/>; its bytes.</summary>
    public static async Task<byte[]> ListAfterAsync(IdentityHost host, MovedWithClients moved, long counter, byte[] previous, params byte[][] grants)
    {
        var manifest = moved.Change2.Manifest;
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var listed = grants
            .Select(g => new ManifestGrant(CredentialGrantVerifier.Verify(g, moved.UserId, manifest.IdentityPublicKey, now).GrantId, SHA256.HashData(g)))
            .OrderBy(g => g.GrantId.ToString("N"), StringComparer.Ordinal)
            .ToList();
        var next = manifest with
        {
            Counter = counter, SignedAtMs = now, PreviousHash = SHA256.HashData(previous), Change = KeyChange.None,
            PreviousIdentityPublicKey = [], PreviousIdentitySignature = [], Grants = listed,
        };
        using var identity = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        byte[][] manifests = [PhoneManifestSigner.Sign(next, identity)];
        using var sent = await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest", body: new { manifests });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        return manifests[0];
    }

    private static byte[] X25519()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }
}
