// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.Writes;

/// <summary>The fields of a new sample a write client signs (<see cref="ClientWriteSignature"/>). Prints no values.</summary>
public sealed record ClientWrite(
    Guid UserId,
    Guid CredentialId,
    string IdempotencyKey,
    string Type,
    long StartUs,
    long EndUs,
    double Value,
    string? Unit,
    bool? CycleStart,
    long SignedAtMs)
{
    public override string ToString() => nameof(ClientWrite);
}
