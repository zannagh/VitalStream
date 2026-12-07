// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>The new root key sealed under the recovery code (<c>recovery-seal</c>), and the code's verifier.</summary>
public sealed record MoveRecovery(Guid RecoveryId, byte[]? Sealed, byte[]? Verifier)
{
    public override string ToString() => nameof(MoveRecovery);
}
