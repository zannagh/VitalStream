// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>What a manifest says apart from its place in the chain and its time.</summary>
internal sealed record ManifestContent(
    byte[] Identity,
    long KeyEpoch,
    ManifestPhone? Phone,
    IReadOnlyList<ManifestGroupKey> Groups,
    IReadOnlyList<ManifestGrant> Grants)
{
    public static ManifestContent Nothing { get; } = new([], 0, null, [], []);

    public static ManifestContent Of(PhoneManifestPin pin) => new(pin.IdentityPublicKey, pin.KeyEpoch, pin.Phone, pin.Listed, pin.Grants);

    public static ManifestContent Of(PhoneManifest manifest) =>
        new(manifest.IdentityPublicKey, manifest.KeyEpoch, manifest.Phones[0], manifest.Groups, manifest.Grants);

    public static ManifestContent Of(KeyManifest old) => new(old.IdentityPublicKey, old.KeyEpoch, null, old.Groups, []);

    public bool IsSameAs(ManifestContent other) =>
        KeyEpoch == other.KeyEpoch
        && Identity.AsSpan().SequenceEqual(other.Identity)
        && Text(Phone) == Text(other.Phone)
        && Groups.Select(Text).SequenceEqual(other.Groups.Select(Text))
        && Grants.Select(Text).SequenceEqual(other.Grants.Select(Text));

    /// <summary>What <paramref name="manifest"/> changed from this content.</summary>
    public CorrectionStep StepTo(PhoneManifest manifest)
    {
        var next = Of(manifest);
        var changed = Groups.Select(Text).ToHashSet(StringComparer.Ordinal);
        changed.SymmetricExceptWith(next.Groups.Select(Text));
        return new CorrectionStep(
            manifest.Counter,
            manifest.SignedAtMs,
            manifest.Change,
            !Identity.AsSpan().SequenceEqual(next.Identity),
            Text(Phone) != Text(next.Phone),
            [.. Groups.Concat(next.Groups).Where(g => changed.Contains(Text(g))).Select(g => g.Group).Distinct().Order(StringComparer.Ordinal)],
            Missing(next.Grants, Grants),
            Missing(Grants, next.Grants));
    }

    private static List<Guid> Missing(IReadOnlyList<ManifestGrant> from, IReadOnlyList<ManifestGrant> other)
    {
        var known = other.Select(Text).ToHashSet(StringComparer.Ordinal);
        return [.. from.Where(g => !known.Contains(Text(g))).Select(g => g.GrantId)];
    }

    private static string Text(ManifestGroupKey group) => $"{group.Group} {group.GroupEpoch} {Convert.ToHexString(group.PublicKey)}";

    private static string Text(ManifestGrant grant) => $"{grant.GrantId} {Convert.ToHexString(grant.Hash)}";

    private static string Text(ManifestPhone? phone) => phone is null
        ? string.Empty
        : $"{phone.PhoneId} {Convert.ToHexString(phone.SealingPublicKey)} {Convert.ToHexString(phone.UploadPublicKey)}";
}
