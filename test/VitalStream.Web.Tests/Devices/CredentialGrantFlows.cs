// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Authentication.Uploads;
using VitalStream.Crypto.DataKeys;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The phone's approval of API readers and webhooks: grants it signs, lists and sends.</summary>
internal static class CredentialGrantFlows
{
    public const string GrantsPath = "/sync/v1/credential-grants";

    /// <summary>
    /// An account made by phone setup, its phone's genesis committed, with a reader of vitals and a webhook of vitals made
    /// after it on the web.
    /// </summary>
    public static async Task<MovedWithClients> MovedWithClientsAsync(IdentityHost host)
    {
        var (userId, browser, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host, owner: true);
        var (readerId, _) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["vitals"]));
        var (hookId, secret) = await WebhookFlows.CreatedAsync(browser);
        return new MovedWithClients(userId, browser, phone, readerId, hookId, WebhookFlows.CredentialId(secret), genesis);
    }

    /// <summary>
    /// A phone-setup account (not the owner, so several can share a host) with a reader of vitals that its phone has granted:
    /// the grant listed in the manifest and its wrap uploaded, so the credential holds key material to lose when revoked.
    /// </summary>
    public static async Task<(MovedWithClients Moved, Guid Id, string Credential)> GrantedReaderAsync(IdentityHost host)
    {
        var (userId, browser, phone, genesis) = await PhoneSetupFlows.ReadyAsync(host);
        var moved = new MovedWithClients(userId, browser, phone, Guid.Empty, Guid.Empty, Guid.Empty, genesis);
        var (id, credential) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["vitals"]));
        var grant = Grant(moved, id, host.Clock.GetUtcNow());
        await ListAsync(host, moved, grant);
        using var uploaded = await PostAsync(moved, Upload(moved, id, grant));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        return (moved, id, credential);
    }

    /// <summary>
    /// The account after a routine rotation through the kit endpoint: every group one epoch up, so what was stored before
    /// is older history. The rotation follows the change 2 unless <paramref name="counter"/> and <paramref name="previous"/>
    /// name a later manifest. The returned change holds the new keys' seeds, the new group keys and the new recovery code.
    /// </summary>
    public static async Task<MovedWithClients> RotatedAsync(IdentityHost host, MovedWithClients moved, long? counter = null, byte[]? previous = null)
    {
        var (identitySeed, uploadSeed) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
        var groupKeys = moved.Change2.Manifest.Groups.ToDictionary(g => g.Group, _ => NewX25519Private());
        var rotation = Rotation(
            host, moved, counter ?? moved.Change2.Manifest.Counter + 1, previous ?? moved.Change2.Signed, identitySeed: identitySeed, uploadSeed: uploadSeed, groupKeys: groupKeys);
        var (next, _, _, _) = PhoneManifestCodec.Parse(rotation);
        var seals = next.Groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey)).Prepend(Seal("identity", 0, next.IdentityPublicKey)).ToList();
        var (recovery, code, recoveryId) = KnownRecovery(moved.UserId);
        var verifier = RecoveryVerifier.Derive(moved.Change2.RecoveryCode, moved.UserId, moved.Change2.RecoveryId);
        var body = new { manifest = rotation, seals, recovery, proof = RecoveryVerifier.Proof(verifier, moved.UserId, moved.Change2.RecoveryId, rotation) };
        using (var sent = await moved.Phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest/kit", body: body))
        {
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        return moved with { Change2 = new MovedChange2(body, rotation, next, identitySeed, uploadSeed, code, recoveryId, groupKeys) };
    }

    /// <summary>A batch of <paramref name="uuids"/> sealed to the group key the account's current manifest lists.</summary>
    public static (BatchUpload Batch, DataKey DataKey) SealedToManifest(
        MovedWithClients moved, IReadOnlyList<Guid> uuids, string group = "activity", string type = SyntheticBatch.StepType)
    {
        var manifest = moved.Change2.Manifest;
        var listed = manifest.Groups.Single(g => g.Group == group);
        return SyntheticBatch.SealTo(moved.UserId, (int)manifest.KeyEpoch, group, (int)listed.GroupEpoch, listed.PublicKey, uuids, type);
    }

    /// <summary>
    /// A grant of the moved account's <paramref name="groups"/> (vitals unless named) to <paramref name="credentialId"/>, for
    /// <paramref name="days"/> days.
    /// </summary>
    public static byte[] Grant(
        MovedWithClients moved,
        Guid credentialId,
        DateTimeOffset now,
        byte[]? receiver = null,
        int days = 30,
        string access = "read",
        IReadOnlyList<string>? groups = null)
    {
        var manifest = moved.Change2.Manifest;
        var granted = (groups ?? ["vitals"]).Order(StringComparer.Ordinal)
            .Select(name => new GrantGroup(name, manifest.Groups.Single(g => g.Group == name).GroupEpoch)).ToList();
        var grant = new CredentialGrant(
            moved.UserId, Guid.NewGuid(), manifest.KeyEpoch, [.. receiver ?? ReceiverKey.Shared.PublicBytes],
            [.. granted], credentialId, now.ToUnixTimeMilliseconds(), now.AddDays(days).ToUnixTimeMilliseconds(), access);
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

    /// <summary>
    /// The upload for <paramref name="grant"/> of <paramref name="groups"/>, as the phone makes it: one wrap per group of the
    /// group key the phone holds, so the reader opens what was sealed to the manifest's keys.
    /// </summary>
    public static object UploadWithKeys(MovedWithClients moved, Guid credentialId, byte[] grant, IReadOnlyList<string> groups)
    {
        var manifest = moved.Change2.Manifest;
        var keys = moved.Change2.GroupKeys ?? throw new InvalidOperationException("This test phone kept no group keys.");
        var wraps = groups.Select(group =>
        {
            var epoch = manifest.Groups.Single(g => g.Group == group).GroupEpoch;
            using var groupKey = ImportX25519(keys[group]);
            var wrapId = Guid.NewGuid();
            var sealedKey = ReceiverWraps.Seal(groupKey, ReceiverKey.Shared.PublicBytes, new WrapHeader(moved.UserId, wrapId, manifest.KeyEpoch), credentialId, group, epoch);
            return new { wrapId, group, groupEpoch = epoch, enc = sealedKey.EncapsulatedKey, ciphertext = sealedKey.Ciphertext };
        }).ToList();
        return new { credentialId, grant, wraps };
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
        var seals = next.Groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .Prepend(Seal("identity", 0, next.IdentityPublicKey)).ToList();
        return new { manifest = change, seals, recovery = RecoveryFlows.NewRecovery(moved.UserId) };
    }

    /// <summary>
    /// The change 3 that <see cref="RotateAsync"/> sends, as signed and co-signed bytes; with <paramref name="to"/>, the change
    /// that moves the keys to that phone; with <paramref name="groupKeys"/> (raw private keys by group), the new group keys.
    /// </summary>
    public static byte[] Rotation(
        IdentityHost host,
        MovedWithClients moved,
        long counter,
        byte[] previous,
        Guid? to = null,
        byte[]? identitySeed = null,
        byte[]? uploadSeed = null,
        IReadOnlyDictionary<string, byte[]>? groupKeys = null)
    {
        var manifest = moved.Change2.Manifest;
        using var oldIdentity = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        using var newIdentity = SigningKeys.FromSeed(identitySeed ?? RandomNumberGenerator.GetBytes(32));

        // A new identity key comes with new phone keys and new group keys, each group one epoch up: none may be used before.
        using var newUpload = SigningKeys.FromSeed(uploadSeed ?? RandomNumberGenerator.GetBytes(32));
        var phoneId = to ?? manifest.SigningPhoneId;
        var phone = new ManifestPhone(phoneId, X25519(), SigningKeys.PublicKeyBytes(newUpload));
        var next = manifest with
        {
            KeyEpoch = manifest.KeyEpoch + 1, Counter = counter, SignedAtMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), SigningPhoneId = phoneId,
            PreviousHash = SHA256.HashData(previous), Change = KeyChange.Rotation, IdentityPublicKey = SigningKeys.PublicKeyBytes(newIdentity),
            PreviousIdentityPublicKey = [], PreviousIdentitySignature = [], Grants = [], Phones = [phone],
            Groups = [.. manifest.Groups.Select(g => new ManifestGroupKey(g.Group, g.GroupEpoch + 1, groupKeys is null ? X25519() : PublicOf(groupKeys[g.Group])))],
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
