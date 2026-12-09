// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The pinned phone's signed word that it uploaded a group's history again under <see cref="GroupEpoch"/>: its own
/// retirement id, the key epoch, how many samples it saw left under older epochs and the group's newest change number.
/// </summary>
public sealed record HistoryRetireRequest(
    Guid RetirementId, string? Group, long GroupEpoch, long KeyEpoch, long Count, long HighWaterSeq, long AtMs, byte[]? Signature)
{
    public override string ToString() => nameof(HistoryRetireRequest);
}
