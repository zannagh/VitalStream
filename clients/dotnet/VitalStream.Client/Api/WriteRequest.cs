// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Client.Api;

/// <summary>A sample to write through the owner's phone; needs a credential with a write scope.</summary>
/// <param name="IdempotencyKey">1 to 64 of <c>A-Z a-z 0-9 - _ . :</c>; a retry with the same key returns the same write.</param>
/// <param name="Type">The type identifier.</param>
/// <param name="StartUs">Start, microseconds since 1970, UTC.</param>
/// <param name="EndUs">End, microseconds since 1970, UTC.</param>
/// <param name="Value">The quantity, or a category's raw value.</param>
/// <param name="Unit">The type's one accepted unit for a quantity; null for a category.</param>
/// <param name="CycleStart">Only for menstrual flow: whether the sample begins a cycle.</param>
/// <param name="SignedAtMs">On an account whose phone holds the keys: when the client signed, Unix milliseconds.</param>
/// <param name="Signature">On an account whose phone holds the keys: the client's Ed25519 signature over the write.</param>
public sealed record WriteRequest(
    string IdempotencyKey,
    string Type,
    long StartUs,
    long EndUs,
    double Value,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Unit = null,
    bool? CycleStart = null,
    long? SignedAtMs = null,
    byte[]? Signature = null);
