// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// What the recovery device sends: its change 4, the recovery code that proves the owner holds the kit (only its
/// verifier is stored), the new keys sealed under the new RK, and the new recovery seal with its verifier.
/// </summary>
public sealed record RecoveryRequest(byte[]? Manifest, byte[]? Code, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery)
{
    public override string ToString() => nameof(RecoveryRequest);
}
