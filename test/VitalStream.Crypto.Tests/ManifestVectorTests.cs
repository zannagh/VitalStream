// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.Tests;

/// <summary>The key-manifest vectors under <c>test/vectors/vs1/manifest.json</c>, shared with the Swift client.</summary>
public sealed class ManifestVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/manifest.json");

    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(Long(Vectors, "now_unix"));

    public static TheoryData<string> CheckNames()
    {
        var data = new TheoryData<string>();
        foreach (var check in Vectors.GetProperty("checks").EnumerateArray())
        {
            data.Add(check.Text("name"));
        }

        return data;
    }

    [Fact]
    public void Keys_HaveThePublishedPublicKeysAndFingerprints()
    {
        foreach (var entry in Vectors.GetProperty("keys").EnumerateObject())
        {
            using var key = SigningKeys.FromSeed(entry.Value.Hex("seed"));
            var role = entry.Name.StartsWith("ik", StringComparison.Ordinal) ? SigningKeys.IdentityRole : SigningKeys.QueueSigningRole;

            Assert.Equal(entry.Value.Hex("public_key"), SigningKeys.PublicKeyBytes(key));
            Assert.Equal(entry.Value.Hex("fingerprint"), SigningKeys.Fingerprint(role, SigningKeys.PublicKeyBytes(key)));
        }
    }

    [Fact]
    public void Manifests_SignAsPublished()
    {
        foreach (var entry in Vectors.GetProperty("manifests").EnumerateArray())
        {
            using var identity = Seed(entry.Text("identity"));
            var userId = Guid.Parse(entry.Text("user_id"));
            var keyEpoch = Long(entry, "key_epoch");
            var forCause = entry.GetProperty("for_cause").GetBoolean();
            byte[]? previousKey = null;
            byte[]? previousSignature = null;
            if (entry.GetProperty("previous_identity").ValueKind == JsonValueKind.String)
            {
                using var previous = Seed(entry.Text("previous_identity"));
                previousKey = SigningKeys.PublicKeyBytes(previous);
                previousSignature = ManifestSigner.CrossSign(previous, userId, SigningKeys.PublicKeyBytes(identity), keyEpoch, forCause);
                Assert.Equal(entry.Hex("previous_identity_signature"), previousSignature);
            }

            using var queueSigning = Seed(entry.Text("queue_signing"));
            var groups = entry.GetProperty("groups").EnumerateArray()
                .Select(g => new ManifestGroupKey(g.Text("group"), Long(g, "group_epoch"), g.Hex("public_key")))
                .ToList();
            var manifest = new KeyManifest(
                userId,
                keyEpoch,
                Long(entry, "counter"),
                SigningKeys.PublicKeyBytes(identity),
                SigningKeys.PublicKeyBytes(queueSigning),
                groups,
                previousKey,
                previousSignature,
                forCause);

            Assert.Equal(entry.Hex("signed"), ManifestSigner.Sign(manifest, identity));
        }
    }

    [Theory]
    [MemberData(nameof(CheckNames))]
    public void Checks_AcceptRotateOrRefuseAsPublished(string name)
    {
        var check = Vectors.GetProperty("checks").EnumerateArray().Single(c => c.Text("name") == name);
        var signed = check.Hex("signed");
        var expect = check.Text("expect");

        if (expect == "fail")
        {
            Assert.Throws<CryptographicException>(() => Run(check, signed));
            return;
        }

        var result = Run(check, signed);
        var outcome = expect switch
        {
            "rotated" => ManifestOutcome.IdentityRotated,
            "confirm" => ManifestOutcome.NeedsConfirmation,
            _ => ManifestOutcome.Accepted,
        };
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(SHA256.HashData(signed), result.Pin.ManifestHash);
        Assert.Equal(result.Manifest.Counter, result.Pin.Counter);
    }

    private static ManifestCheck Run(JsonElement check, byte[] signed)
    {
        if (check.TryGetProperty("first_use", out var firstUse))
        {
            return ManifestVerifier.VerifyFirstUse(
                signed,
                Guid.Parse(firstUse.Text("user_id")),
                firstUse.Hex("identity_fingerprint"),
                firstUse.Hex("queue_signing_fingerprint"),
                Now);
        }

        var pin = check.GetProperty("pin");
        return ManifestVerifier.Verify(signed, new ManifestPin(
            Guid.Parse(pin.Text("user_id")),
            pin.Hex("identity_public_key"),
            Long(pin, "key_epoch"),
            Long(pin, "counter"),
            pin.Hex("manifest_hash")),
            Now);
    }

    private static Key Seed(string name) => SigningKeys.FromSeed(Vectors.GetProperty("keys").GetProperty(name).Hex("seed"));

    private static long Long(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);
}
