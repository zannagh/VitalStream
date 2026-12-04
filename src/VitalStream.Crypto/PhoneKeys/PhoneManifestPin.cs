// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What is kept from the last accepted manifest. <paramref name="Groups"/> holds the newest key ever seen for each
/// group, <paramref name="UsedKeys"/> the SHA-256 (lowercase hex) of every public key ever seen.
/// <paramref name="Listed"/> and <paramref name="Grants"/> are the last manifest's own lists, and <paramref name="Recent"/>
/// what it and the latest earlier manifests changed, oldest first: a time correction is checked against them.
/// <paramref name="NotBeforeMs"/> is the earliest time a correction may have, if a handover set one.
/// </summary>
public sealed record PhoneManifestPin(
    Guid UserId,
    byte[] IdentityPublicKey,
    long KeyEpoch,
    long Counter,
    long SignedAtMs,
    byte[] ManifestHash,
    ManifestPhone Phone,
    IReadOnlyList<GroupKeyMark> Groups,
    IReadOnlyList<ManifestGroupKey> Listed,
    IReadOnlyList<ManifestGrant> Grants,
    IReadOnlyList<ManifestStep> Recent,
    long? NotBeforeMs,
    IReadOnlySet<string> UsedKeys)
{
    public override string ToString() => nameof(PhoneManifestPin);
}
