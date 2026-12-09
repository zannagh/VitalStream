// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// A request to write one sample through the owner's phone. Times are microseconds since the Unix epoch, UTC.
/// <c>unit</c> is the type's one accepted unit (HealthKit syntax) for a quantity and absent for a category, whose
/// <c>value</c> is its raw value. <c>cycleStart</c> says whether a menstrual-flow sample begins a cycle: required for that
/// type, refused for every other. <c>idempotencyKey</c> (1 to 64 of <c>A-Z a-z 0-9 - _ . :</c>) makes a retry return
/// the same write. On an account whose phone holds the keys, <c>signature</c> is the write client's Ed25519 signature over
/// the write and <c>signedAtMs</c> when it signed, in Unix milliseconds (docs/phone-keys.md, vector
/// <c>vs1/client-write.json</c>); both are required there and come together everywhere.
/// </summary>
public sealed record ApiWriteRequest(
    string? IdempotencyKey,
    string? Type,
    long? StartUs,
    long? EndUs,
    double? Value,
    string? Unit,
    bool? CycleStart = null,
    long? SignedAtMs = null,
    byte[]? Signature = null)
{
    /// <summary>Prints no values: they are health data.</summary>
    public override string ToString() => nameof(ApiWriteRequest);
}
