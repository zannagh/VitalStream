// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>Counts and the refused sample UUIDs (already stored, or tombstoned), never a reason that echoes a value.</summary>
public sealed record UploadResult(UploadOutcome Outcome, int Accepted = 0, IReadOnlyList<Guid>? Rejected = null)
{
    public static readonly UploadResult NotAllowed = new(UploadOutcome.NotAllowed);
}
