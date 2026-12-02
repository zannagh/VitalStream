// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>The stored result of an upload batch, used to replay retries.</summary>
public sealed class UploadBatch
{
    public Guid DeviceId { get; set; }

    public Guid BatchId { get; set; }

    public Guid UserId { get; set; }

    public required byte[] ContentHash { get; set; }

    /// <summary>Counts only, as a JSON object. Never reasons that echo uploaded values.</summary>
    public required string ResultCounts { get; set; }

    /// <summary>No longer written (always empty): a retry works the list out again, so no row grows with a batch.</summary>
    public Guid[] RejectedUuids { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }
}
