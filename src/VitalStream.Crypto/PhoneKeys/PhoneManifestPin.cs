// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What is kept from the last accepted manifest. <paramref name="Groups"/> holds the newest key ever seen for each
/// group, <paramref name="UsedKeys"/> the SHA-256 (lowercase hex) of every public key ever seen.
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
    IReadOnlySet<string> UsedKeys)
{
    public override string ToString() => nameof(PhoneManifestPin);
}
