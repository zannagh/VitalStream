// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;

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

    /// <summary>Compares every field byte by byte and in order; Assert.Equivalent ignores order.</summary>
    private static void AssertSame(PhoneManifestPin expected, PhoneManifestPin actual)
    {
        Assert.Equal(expected.UserId, actual.UserId);
        Assert.Equal(expected.IdentityPublicKey, actual.IdentityPublicKey);
        Assert.Equal(expected.KeyEpoch, actual.KeyEpoch);
        Assert.Equal(expected.Counter, actual.Counter);
        Assert.Equal(expected.SignedAtMs, actual.SignedAtMs);
        Assert.Equal(expected.ManifestHash, actual.ManifestHash);
        Assert.Equal(expected.Phone.PhoneId, actual.Phone.PhoneId);
        Assert.Equal(expected.Phone.SealingPublicKey, actual.Phone.SealingPublicKey);
        Assert.Equal(expected.Phone.UploadPublicKey, actual.Phone.UploadPublicKey);
        Assert.Equal(expected.Groups.Select(Text), actual.Groups.Select(Text));
        Assert.Equal(expected.UsedKeys.Order(StringComparer.Ordinal), actual.UsedKeys.Order(StringComparer.Ordinal));
    }

    private static string Text(GroupKeyMark mark) =>
        $"{mark.Group} {mark.GroupEpoch} {Convert.ToHexString(mark.PublicKey)} {mark.KeyEpoch}";

    private static PhoneManifestCheck Run(JsonElement check)
    {
        var signed = check.Hex("signed");
        if (check.TryGetProperty("first_use", out var first))
        {
            var firstUse = new PhoneManifestFirstUse(
                Guid.Parse(first.Text("user_id")),
                first.Hex("identity_fingerprint"),
                Long(first, "min_key_epoch"),
                Long(first, "min_counter"));
            return PhoneManifestVerifier.VerifyFirstUse(signed, firstUse, Now);
        }

        if (check.TryGetProperty("v1_pin", out var old))
        {
            var oldPin = new ManifestPin(
                Guid.Parse(old.Text("user_id")),
                old.Hex("identity_public_key"),
                Long(old, "key_epoch"),
                Long(old, "counter"),
                old.Hex("manifest_hash"));
            return PhoneManifestVerifier.VerifyHandover(signed, old.Hex("signed"), oldPin, Now);
        }

        return PhoneManifestVerifier.Verify(signed, Pin(check.GetProperty("pin")), Now);
    }

    private static PhoneManifestPin Pin(JsonElement pin) => new(
        Guid.Parse(pin.Text("user_id")),
        pin.Hex("identity_public_key"),
        Long(pin, "key_epoch"),
        Long(pin, "counter"),
        Long(pin, "signed_at_ms"),
        pin.Hex("manifest_hash"),
        Phone(pin.GetProperty("phone")),
        [.. pin.GetProperty("groups").EnumerateArray()
            .Select(g => new GroupKeyMark(g.Text("group"), Long(g, "group_epoch"), g.Hex("public_key"), Long(g, "key_epoch")))],
        pin.GetProperty("used_keys").EnumerateArray().Select(k => k.GetString()!).ToHashSet(StringComparer.Ordinal));

    private static ManifestPhone Phone(JsonElement phone) =>
        new(Guid.Parse(phone.Text("phone_id")), phone.Hex("sealing_key"), phone.Hex("upload_key"));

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
        Groups(entry),
        [.. entry.GetProperty("grants").EnumerateArray().Select(g => new ManifestGrant(Guid.Parse(g.Text("grant_id")), g.Hex("hash")))]);

    private static List<ManifestGroupKey> Groups(JsonElement element) =>
        [.. element.GetProperty("groups").EnumerateArray()
            .Select(g => new ManifestGroupKey(g.Text("group"), Long(g, "group_epoch"), g.Hex("public_key")))];

    private static long Long(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);
}
