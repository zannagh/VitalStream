// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>What one manifest of a corrected run changed, for the owner to read before agreeing.</summary>
public sealed record CorrectionStep(
    long Counter,
    long SignedAtMs,
    KeyChange Change,
    bool IdentityChanged,
    bool PhoneChanged,
    IReadOnlyList<string> GroupsChanged,
    IReadOnlyList<Guid> GrantsAdded,
    IReadOnlyList<Guid> GrantsRemoved)
{
    public override string ToString() => nameof(CorrectionStep);
}
