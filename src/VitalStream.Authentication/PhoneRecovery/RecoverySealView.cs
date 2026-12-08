// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The recovery seal of the account's current key epoch: RK sealed under the recovery code, with what its context names;
/// the newest manifest the anchor vouches for (<see cref="Manifest"/>, signed bytes), and the keys of that epoch sealed
/// under RK (<see cref="Seals"/>: the identity key, every group key and the history keys). The code opens RK on the
/// recovering phone, and RK the keys it needs for its change 4; the server opens none of them.
/// </summary>
public sealed record RecoverySealView(
    Guid RecoveryId,
    long KeyEpoch,
    byte[] IdentityPublicKey,
    byte[] Sealed,
    byte[] Manifest,
    IReadOnlyList<MoveSeal> Seals)
{
    public override string ToString() => nameof(RecoverySealView);
}
