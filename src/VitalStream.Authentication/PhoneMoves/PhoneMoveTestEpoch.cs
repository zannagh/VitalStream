// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>A group and epoch that holds stored data; the phone needs one record of it that opens.</summary>
public sealed record PhoneMoveTestEpoch(string Group, int GroupEpoch)
{
    public override string ToString() => nameof(PhoneMoveTestEpoch);
}
