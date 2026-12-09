// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>What a history retirement signs (<see cref="HistoryRetireSignature"/>).</summary>
public sealed record HistoryRetirementTerms(
    Guid RetirementId, string Group, long GroupEpoch, long KeyEpoch, long Count, long HighWaterSeq, long AtMs)
{
    public override string ToString() => nameof(HistoryRetirementTerms);
}
