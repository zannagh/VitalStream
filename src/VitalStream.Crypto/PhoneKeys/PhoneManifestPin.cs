// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Manifest;

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What is kept from the last accepted manifest. <paramref name="Groups"/> holds the newest key ever seen for each
/// group, also of groups the last manifest no longer lists, so a group cannot come back with an older key.
/// </summary>
public sealed record PhoneManifestPin(
    Guid UserId,
    byte[] IdentityPublicKey,
    long KeyEpoch,
    long Counter,
    long SignedAtMs,
    byte[] ManifestHash,
    IReadOnlyList<ManifestGroupKey> Groups)
{
    public override string ToString() => nameof(PhoneManifestPin);
}
