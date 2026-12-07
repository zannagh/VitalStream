// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// What the recovery device sends: its change 4, the proof that it holds the recovery code
/// (<c>RecoveryVerifier.Proof</c>, bound to the change 4; the code itself never leaves the phone), the new keys sealed
/// under the new RK, and the new recovery seal with its verifier.
/// </summary>
public sealed record RecoveryRequest(byte[]? Manifest, byte[]? Proof, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery)
{
    public override string ToString() => nameof(RecoveryRequest);
}
