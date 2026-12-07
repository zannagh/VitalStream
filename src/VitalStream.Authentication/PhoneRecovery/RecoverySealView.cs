// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The recovery seal of the account's current key epoch: RK sealed under the recovery code, with what its context names.
/// The code opens it on the recovering phone; the server cannot.
/// </summary>
public sealed record RecoverySealView(Guid RecoveryId, long KeyEpoch, byte[] IdentityPublicKey, byte[] Sealed)
{
    public override string ToString() => nameof(RecoverySealView);
}
