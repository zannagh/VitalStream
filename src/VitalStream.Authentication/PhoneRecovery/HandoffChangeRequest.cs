// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// <c>POST /sync/v1/handoff/change</c>: the handoff it follows, the co-signed change 3, the owner's proof of the current
/// recovery code over it (as for a recovery), the new epoch's seals and the new recovery seal.
/// </summary>
public sealed record HandoffChangeRequest(
    Guid HandoffId, byte[]? Manifest, byte[]? Proof, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery)
{
    public override string ToString() => nameof(HandoffChangeRequest);
}
