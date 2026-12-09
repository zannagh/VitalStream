// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// One retirement of a group's samples under older epochs, on the pinned phone's signed word (docs/phone-keys.md, S3).
/// Its id is the phone's and is taken once; the owner can restore exactly its samples within the undo window.
/// </summary>
public sealed class HistoryRetirement
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public TypeGroup Group { get; set; }

    public int GroupEpoch { get; set; }

    public long KeyEpoch { get; set; }

    /// <summary>Gets or sets how many samples it deleted, as the phone signed.</summary>
    public int Retired { get; set; }

    /// <summary>Gets or sets the group's newest change number when the phone looked, as it signed.</summary>
    public long HighWaterSeq { get; set; }

    public Guid DeviceId { get; set; }

    public DateTimeOffset RetiredAt { get; set; }

    public DateTimeOffset? RestoredAt { get; set; }
}
