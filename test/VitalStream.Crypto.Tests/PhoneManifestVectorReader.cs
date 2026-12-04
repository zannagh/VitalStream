// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Crypto.Tests;

/// <summary>Reads pins and lists from the phone-manifest vectors, and compares pins exactly.</summary>
internal static class PhoneManifestVectorReader
{
    /// <summary>Compares every field byte by byte and in order; Assert.Equivalent ignores order.</summary>
    public static void AssertSame(PhoneManifestPin expected, PhoneManifestPin actual)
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
        Assert.Equal(expected.Listed.Select(Text), actual.Listed.Select(Text));
        Assert.Equal(expected.Grants.Select(Text), actual.Grants.Select(Text));
        Assert.Equal(expected.Recent.Select(Text), actual.Recent.Select(Text));
        Assert.Equal(expected.NotBeforeMs, actual.NotBeforeMs);
        Assert.Equal(expected.UsedKeys.Order(StringComparer.Ordinal), actual.UsedKeys.Order(StringComparer.Ordinal));
    }

    public static PhoneManifestPin Pin(JsonElement pin) => new(
        Guid.Parse(pin.Text("user_id")),
        pin.Hex("identity_public_key"),
        Long(pin, "key_epoch"),
        Long(pin, "counter"),
        Long(pin, "signed_at_ms"),
        pin.Hex("manifest_hash"),
        Phone(pin.GetProperty("phone")),
        [.. pin.GetProperty("groups").EnumerateArray()
            .Select(g => new GroupKeyMark(g.Text("group"), Long(g, "group_epoch"), g.Hex("public_key"), Long(g, "key_epoch")))],
        Groups(pin, "listed"),
        Grants(pin),
        [.. pin.GetProperty("recent").EnumerateArray().Select(Step)],
        pin.Text("not_before_ms").Length == 0 ? null : Long(pin, "not_before_ms"),
        pin.GetProperty("used_keys").EnumerateArray().Select(k => k.GetString()!).ToHashSet(StringComparer.Ordinal));

    public static ManifestPhone Phone(JsonElement phone) =>
        new(Guid.Parse(phone.Text("phone_id")), phone.Hex("sealing_key"), phone.Hex("upload_key"));

    public static List<ManifestGroupKey> Groups(JsonElement element, string name) =>
        [.. element.GetProperty(name).EnumerateArray()
            .Select(g => new ManifestGroupKey(g.Text("group"), Long(g, "group_epoch"), g.Hex("public_key")))];

    public static long Long(JsonElement element, string name) => long.Parse(element.Text(name), CultureInfo.InvariantCulture);

    public static List<ManifestGrant> Grants(JsonElement element) =>
        [.. element.GetProperty("grants").EnumerateArray().Select(g => new ManifestGrant(Guid.Parse(g.Text("grant_id")), g.Hex("hash")))];

    public static PhoneManifestFirstUse FirstUse(JsonElement first) => new(
        Guid.Parse(first.Text("user_id")),
        first.Hex("identity_fingerprint"),
        Long(first, "min_key_epoch"),
        Long(first, "min_counter"));

    public static ManifestPin OldPin(JsonElement old) => new(
        Guid.Parse(old.Text("user_id")),
        old.Hex("identity_public_key"),
        Long(old, "key_epoch"),
        Long(old, "counter"),
        old.Hex("manifest_hash"));

    public static ManifestStep Step(JsonElement step) => new(
        Long(step, "counter"),
        Long(step, "signed_at_ms"),
        (KeyChange)Long(step, "change"),
        step.GetProperty("identity_changed").GetBoolean(),
        step.GetProperty("phone_changed").GetBoolean(),
        [.. step.GetProperty("groups_changed").EnumerateArray().Select(g => g.GetString()!)],
        [.. step.GetProperty("grants_added").EnumerateArray().Select(g => Guid.Parse(g.GetString()!))],
        [.. step.GetProperty("grants_removed").EnumerateArray().Select(g => Guid.Parse(g.GetString()!))]);

    /// <summary>A step as one line, so lists of steps compare in order and by value.</summary>
    public static string Text(ManifestStep step) => string.Join(
        '|',
        step.Counter,
        step.SignedAtMs,
        (long)step.Change,
        step.IdentityChanged,
        step.PhoneChanged,
        string.Join(',', step.GroupsChanged),
        string.Join(',', step.GrantsAdded),
        string.Join(',', step.GrantsRemoved));

    private static string Text(GroupKeyMark mark) =>
        $"{mark.Group} {mark.GroupEpoch} {Convert.ToHexString(mark.PublicKey)} {mark.KeyEpoch}";

    private static string Text(ManifestGroupKey group) => $"{group.Group} {group.GroupEpoch} {Convert.ToHexString(group.PublicKey)}";

    private static string Text(ManifestGrant grant) => $"{grant.GrantId} {Convert.ToHexString(grant.Hash)}";
}
