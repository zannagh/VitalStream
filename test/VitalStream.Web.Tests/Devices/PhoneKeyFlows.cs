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
        var groupKeys = new[] { "activity", "body", "sleep", "vitals" }.ToDictionary(g => g, _ => NewX25519Private());
        var groups = groupKeys.Select(g => new ManifestGroupKey(g.Key, 1, PublicOf(g.Value))).ToList();
        var manifest = new PhoneManifest(
            userId, 1, 1, atMs, [], KeyChange.Genesis, SigningKeys.PublicKeyBytes(identity), [], [], phoneId,
            [new ManifestPhone(phoneId, NewX25519(), SigningKeys.PublicKeyBytes(upload))], groups, []);
        var signed = PhoneManifestSigner.Sign(manifest, identity);
        var seals = groups.Select(g => Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .Prepend(Seal("identity", 0, SigningKeys.PublicKeyBytes(identity)))
            .ToList();
        var (recovery, recoveryCode, recoveryId) = KnownRecovery(userId);
        return new MovedChange2(new { manifest = signed, seals, recovery }, signed, manifest, identitySeed, uploadSeed, recoveryCode, recoveryId, groupKeys);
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

    /// <summary>A new X25519 private key, raw, as the phone keeps a group key it may wrap for a reader.</summary>
    public static byte[] NewX25519Private()
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
        return key.Export(KeyBlobFormat.RawPrivateKey);
    }

    /// <summary>The public half of a raw X25519 private key.</summary>
    public static byte[] PublicOf(byte[] privateKey)
    {
        using var key = ImportX25519(privateKey);
        return key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
    }

    /// <summary>A raw X25519 private key as a key that can be wrapped for a reader.</summary>
    public static Key ImportX25519(byte[] privateKey) => Key.Import(
        KeyAgreementAlgorithm.X25519, privateKey, KeyBlobFormat.RawPrivateKey, new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport });
}
