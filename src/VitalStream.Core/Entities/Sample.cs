// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>One health sample: plaintext query metadata plus an encrypted payload.</summary>
public sealed class Sample
{
    public Guid UserId { get; set; }

    /// <summary>The sample UUID assigned on the phone; unique per user only.</summary>
    public Guid Uuid { get; set; }

    public required string Type { get; set; }

    /// <summary>The type's group. The database requires it to equal the group of the batch's data key.</summary>
    public TypeGroup Group { get; set; }

    /// <summary>Start time in microseconds since the Unix epoch, UTC. Bound into the payload's AAD.</summary>
    public long StartUs { get; set; }

    /// <summary>End time in microseconds since the Unix epoch, UTC. Bound into the payload's AAD.</summary>
    public long EndUs { get; set; }

    public Guid SourceId { get; set; }

    public int PayloadVersion { get; set; }

    public Guid DataKeyId { get; set; }

    public byte[]? Nonce { get; set; }

    /// <summary>Null once the undo window of a deleted sample has passed and the payload was purged.</summary>
    public byte[]? Ciphertext { get; set; }

    public Guid UploadedByDevice { get; set; }

    /// <summary>The API credential whose queued write produced this sample, if any.</summary>
    public Guid? WriteCredentialId { get; set; }

    public DateTimeOffset UploadedAt { get; set; }

    public DateTimeOffset? DeleteRequestedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Gets or sets the history retirement that deleted this sample (docs/phone-keys.md, S3): set with <see cref="DeletedAt"/>
    /// instead of <see cref="DeleteRequestedAt"/>, so neither a phone's delete cap nor a device's restore counts it, and
    /// only the restore of that retirement brings it back.
    /// </summary>
    public Guid? RetirementId { get; set; }

    /// <summary>
    /// Position in the change feed. The database assigns a new, higher number when the sample is inserted, deleted or
    /// restored; values set by the application are ignored. Per user, numbers become visible in increasing order.
    /// </summary>
    public long ChangeSeq { get; private set; }
}
