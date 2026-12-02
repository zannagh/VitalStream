// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>A data key, sealed to a group key; records name it.</summary>
public sealed record SealedRecordKey(Guid Id, string Group, int GroupEpoch, byte[] Enc, byte[] Wrapped, byte[] CommitTag)
{
    public override string ToString() => nameof(SealedRecordKey);
}
