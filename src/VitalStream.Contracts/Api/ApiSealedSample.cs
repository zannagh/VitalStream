// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>One sealed record (<c>records</c> holds exactly one), in the form of a page.</summary>
public sealed record ApiSealedSample(SealedKeys Keys, IReadOnlyList<SealedRecord> Records)
{
    public override string ToString() => nameof(ApiSealedSample);
}
