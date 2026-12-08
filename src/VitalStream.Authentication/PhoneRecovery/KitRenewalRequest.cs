// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.PhoneMoves;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// <c>POST /sync/v1/phone-manifest/kit</c>: the pinned phone's change 4 for a lost recovery kit, the keys of the new epoch
/// sealed under its new RK, the new recovery seal with its verifier, and, when the owner still has the current kit, the
/// proof of its code over the change 4 (as a recovery's): with it the new kit takes effect at once, without it after 24
/// hours.
/// </summary>
public sealed record KitRenewalRequest(byte[]? Manifest, IReadOnlyList<MoveSeal>? Seals, MoveRecovery? Recovery, byte[]? Proof = null)
{
    public override string ToString() => nameof(KitRenewalRequest);
}
