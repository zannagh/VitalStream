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

namespace VitalStream.Web.Tests.Devices;

/// <summary>The manifests, seals and refusals of a synthetic phone that holds an account's keys.</summary>
internal static class PhoneKeyFlows
{
    /// <summary>
    /// The account's genesis for <paramref name="phoneId"/>, with what the phone keeps (the signed manifest, its content,
    /// the seeds of its identity and upload keys, and the recovery code), and the body that finishes phone setup.
    /// </summary>
    public static MovedChange2 SignedGenesis(Guid userId, Guid phoneId, long atMs)
    {
        var identitySeed = RandomNumberGenerator.GetBytes(32);
        var uploadSeed = RandomNumberGenerator.GetBytes(32);
        using var identity = SigningKeys.FromSeed(identitySeed);
        using var upload = SigningKeys.FromSeed(uploadSeed);
        var groups = new[] { "activity", "sleep", "vitals" }.Select(g => new ManifestGroupKey(g, 1, NewX25519())).ToList();
        var manifest = new PhoneManifest(
            userId, 1, 1, atMs, [], KeyChange.Genesis, SigningKeys.PublicKeyBytes(identity), [], [], phoneId,
            [new ManifestPhone(phoneId, NewX25519(), SigningKeys.PublicKeyBytes(upload))], groups, []);
        var signed = PhoneManifestSigner.Sign(manifest, identity);
        var seals = groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .Prepend(Seal("identity", 0, SigningKeys.PublicKeyBytes(identity)))
            .ToList();
        var (recovery, recoveryCode, recoveryId) = KnownRecovery(userId);
        return new MovedChange2(new { manifest = signed, seals, recovery }, signed, manifest, identitySeed, uploadSeed, recoveryCode, recoveryId);
    }

    /// <summary>A new recovery seal with the verifier of a new code, and that code and its id.</summary>
    public static (object Recovery, byte[] Code, Guid Id) KnownRecovery(Guid userId)
    {
        var code = RandomNumberGenerator.GetBytes(RecoveryVerifier.CodeSize);
        var id = Guid.NewGuid();
        var recovery = new
        {
            recoveryId = id,
            @sealed = RandomNumberGenerator.GetBytes(80),
            verifier = RecoveryVerifier.Derive(code, userId, id),
        };
        return (recovery, code, id);
    }

    public static async Task AssertRefusedAsync(HttpResponseMessage response, string reason)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(reason, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        }
    }

    public static object Seal(string target, long groupEpoch, byte[] publicKey) =>
        new { target, groupEpoch, publicKey, @sealed = RandomNumberGenerator.GetBytes(80) };

    public static byte[] NewX25519()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }
}
