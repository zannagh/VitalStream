// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// What one accepted manifest changed from the one before. A pin keeps these of its last manifests, so the owner of a device
/// that already accepted future-dated manifests is shown the same changes as everyone else.
/// </summary>
public sealed record ManifestStep(
    long Counter,
    long SignedAtMs,
    KeyChange Change,
    bool IdentityChanged,
    bool PhoneChanged,
    IReadOnlyList<string> GroupsChanged,
    IReadOnlyList<Guid> GrantsAdded,
    IReadOnlyList<Guid> GrantsRemoved)
{
    public override string ToString() => nameof(ManifestStep);
}
