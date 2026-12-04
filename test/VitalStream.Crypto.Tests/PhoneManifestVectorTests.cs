// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using static VitalStream.Crypto.Tests.PhoneManifestVectorReader;

namespace VitalStream.Crypto.Tests;

/// <summary><c>test/vectors/vs1/phone-manifest.json</c>, shared with the Swift client.</summary>
public sealed class PhoneManifestVectorTests
{
    private static readonly JsonElement Vectors = VectorFile.Load("vs1/phone-manifest.json");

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
    public void Manifests_SignAsPublished_AndReadBack()
    {
        foreach (var entry in Vectors.GetProperty("manifests").EnumerateArray())
        {
            using var identity = SigningKeys.FromSeed(entry.Hex("identity_seed"));
            var previousSeed = entry.Hex("previous_identity_seed");
            using var previous = previousSeed.Length == 0 ? null : SigningKeys.FromSeed(previousSeed);
            var manifest = Expected(entry, SigningKeys.PublicKeyBytes(identity));

            var signed = PhoneManifestSigner.Sign(manifest, identity, previous);

            Assert.Equal(entry.Hex("signed"), signed);
            Assert.Equal(manifest.Grants.Select(g => g.GrantId), PhoneManifestCodec.Parse(signed).Manifest.Grants.Select(g => g.GrantId));
        }
    }

    [Theory]
    [MemberData(nameof(CheckNames))]
    public void Checks_AcceptOrRefuseForThePublishedReason(string name)
    {
        var check = Vectors.GetProperty("checks").EnumerateArray().Single(c => c.Text("name") == name);
        var expect = check.Text("expect");
        ManifestOutcome? outcome = expect switch
        {
            "ok" => ManifestOutcome.Accepted,
            "rotated" => ManifestOutcome.IdentityRotated,
            "confirm" => ManifestOutcome.NeedsConfirmation,
            _ => null,
        };
        if (outcome is not null)
        {
            var result = Run(check);
            Assert.Equal(outcome, result.Outcome);
            Assert.Equal(outcome == ManifestOutcome.NeedsConfirmation, result.Pin is null);
            AssertSame(Pin(check.GetProperty("next_pin")), result.Pin ?? result.PendingPin!.ConfirmedByOwner());
            return;
        }

        var refusal = Enum.Parse<PhoneManifestRefusal>(expect.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true);
        Assert.Equal(refusal, Assert.Throws<PhoneManifestException>(() => Run(check)).Refusal);
    }

    [Fact]
    public void TheOldFormat_AndTheNewOne_AreNeverReadAsEachOther()
    {
        var signed = Vectors.GetProperty("manifests")[0].Hex("signed");

        Assert.Throws<CryptographicException>(() => ManifestSigner.Decode(signed));
    }

    [Fact]
    public void APinAtTheLargestCounter_RefusesWithoutOverflow()
    {
        var check = Vectors.GetProperty("checks").EnumerateArray().Single(c => c.Text("name") == "next manifest");
        var pin = Pin(check.GetProperty("pin")) with { Counter = long.MaxValue };

        var refused = Assert.Throws<PhoneManifestException>(() => PhoneManifestVerifier.Verify(check.Hex("signed"), pin, Now));
        Assert.Equal(PhoneManifestRefusal.Rollback, refused.Refusal);
    }

    [Fact]
    public void ThePinComparison_SeesScrambledBytes()
    {
        var pin = Pin(Vectors.GetProperty("checks")[0].GetProperty("next_pin"));

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSame(pin, pin with { ManifestHash = [.. Enumerable.Reverse(pin.ManifestHash)] }));
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertSame(pin, pin with { Groups = [.. Enumerable.Reverse(pin.Groups)] }));
    }

    private static PhoneManifestCheck Run(JsonElement check)
    {
        var signed = check.Hex("signed");
        if (check.TryGetProperty("first_use", out var first))
        {
            return PhoneManifestVerifier.VerifyFirstUse(signed, FirstUse(first), Now);
        }

        if (check.TryGetProperty("v1_pin", out var old))
        {
            return PhoneManifestVerifier.VerifyHandover(signed, old.Hex("signed"), OldPin(old), Now);
        }

        return PhoneManifestVerifier.Verify(signed, Pin(check.GetProperty("pin")), Now);
    }

    private static PhoneManifest Expected(JsonElement entry, byte[] identity) => new(
        Guid.Parse(entry.Text("user_id")),
        Long(entry, "key_epoch"),
        Long(entry, "counter"),
        Long(entry, "signed_at_ms"),
        entry.Hex("previous_hash"),
        (KeyChange)Long(entry, "change"),
        identity,
        [],
        [],
        Guid.Parse(entry.Text("signing_phone_id")),
        [.. entry.GetProperty("phones").EnumerateArray().Select(Phone)],
        Groups(entry, "groups"),
        Grants(entry));
}
