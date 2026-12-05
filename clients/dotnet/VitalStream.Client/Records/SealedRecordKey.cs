// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Records;

/// <summary>A data key sealed to its group key (HPKE), with the tag that commits records to it.</summary>
public sealed record SealedRecordKey(Guid Id, string Group, int GroupEpoch, byte[] Enc, byte[] Wrapped, byte[] CommitTag);
