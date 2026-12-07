// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>A recovery device for a moved account, and the change 4 it sends with the code's proof.</summary>
internal static class RecoveryFlows
{
    public const string RecoveryPath = "/sync/v1/recovery";

    /// <summary>A recovery device added through the moved account's session.</summary>
    public static async Task<SyntheticPhone> AddRecoveryDeviceAsync(IdentityHost host, MovedWithClients moved)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        using var added = await moved.Browser.PostAsync("/account/recovery-device", Body(secret));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        return SyntheticPhone.Forged(host, (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deviceId").GetGuid(), secret);
    }

    public static object Body(byte[] secret)
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        return new
        {
            publicKey = key.PublicKey.Export(KeyBlobFormat.RawPublicKey), secretHash = SHA256.HashData(secret),
            model = "SyntheticPhone2,1", osVersion = "0.0",
        };
    }

    /// <summary>
    /// The change 4 after the change 2, cross-signed by the old identity key, naming <paramref name="deviceId"/> as the
    /// phone, with new phone and group keys, their seals, a new recovery seal, and a proof made with <paramref name="code"/>
    /// (the code itself is never sent).
    /// </summary>
    public static object Change4(IdentityHost host, MovedWithClients moved, Guid deviceId, byte[] code)
    {
        var old = moved.Change2.Manifest;
        using var previous = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        using var identity = SigningKeys.FromSeed(RandomNumberGenerator.GetBytes(32));
        using var upload = SigningKeys.FromSeed(RandomNumberGenerator.GetBytes(32));
        var groups = old.Groups.Select(g => new ManifestGroupKey(g.Group, g.GroupEpoch + 1, NewX25519())).ToList();
        var manifest = old with
        {
            KeyEpoch = old.KeyEpoch + 1, Counter = old.Counter + 1, SignedAtMs = host.Clock.GetUtcNow().ToUnixTimeMilliseconds(),
            PreviousHash = SHA256.HashData(moved.Change2.Signed), Change = KeyChange.RotationForCause,
            IdentityPublicKey = SigningKeys.PublicKeyBytes(identity), PreviousIdentityPublicKey = [], PreviousIdentitySignature = [],
            SigningPhoneId = deviceId, Phones = [new ManifestPhone(deviceId, NewX25519(), SigningKeys.PublicKeyBytes(upload))],
            Groups = groups, Grants = [],
        };
        var seals = groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey)).Prepend(Seal("identity", 0, manifest.IdentityPublicKey)).ToList();
        var recoveryId = Guid.NewGuid();
        var recovery = new
        {
            recoveryId, @sealed = RandomNumberGenerator.GetBytes(80),
            verifier = RecoveryVerifier.Derive(RandomNumberGenerator.GetBytes(RecoveryVerifier.CodeSize), moved.UserId, recoveryId),
        };
        var signed = PhoneManifestSigner.Sign(manifest, identity, previous);
        var verifier = RecoveryVerifier.Derive(code, moved.UserId, moved.Change2.RecoveryId);
        var proof = RecoveryVerifier.Proof(verifier, moved.UserId, moved.Change2.RecoveryId, signed);
        return new { manifest = signed, proof, seals, recovery };
    }

    /// <summary>A new recovery seal and verifier, as the pinned phone sends them to replace the recovery code.</summary>
    public static object NewRecovery(Guid userId)
    {
        var recoveryId = Guid.NewGuid();
        return new
        {
            recoveryId, @sealed = RandomNumberGenerator.GetBytes(80),
            verifier = RecoveryVerifier.Derive(RandomNumberGenerator.GetBytes(RecoveryVerifier.CodeSize), userId, recoveryId),
        };
    }
}
