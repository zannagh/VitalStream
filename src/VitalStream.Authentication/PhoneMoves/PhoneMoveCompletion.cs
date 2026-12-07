// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>What the phone sends to complete a move: the change 2 manifest, its key seals and the recovery seal.</summary>
public sealed record PhoneMoveCompletion(Guid MoveId, byte[]? Manifest, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery)
{
    public override string ToString() => nameof(PhoneMoveCompletion);
}
