// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// A recovery waiting its 24 hours, as the anchor file holds it: the SHA-256 (hex) of the whole stored request (its change
/// 4, proof, seals and new recovery seal with its verifier), the recovery device that sent it, and when it was asked.
/// </summary>
public sealed record PhoneRecoveryAnchor(string RequestHash, Guid DeviceId, DateTimeOffset RequestedAt)
{
    public override string ToString() => nameof(PhoneRecoveryAnchor);
}
