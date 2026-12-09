// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>Counts and the refused sample UUIDs (already stored, or tombstoned), never a reason that echoes a value.</summary>
/// <summary>
/// What became of a batch. <c>Resealed</c> counts, of the accepted, the samples the account held under an older epoch and
/// sealed again in place (the history re-sync); the phone counts them per group.
/// </summary>
public sealed record UploadResult(UploadOutcome Outcome, int Accepted = 0, IReadOnlyList<Guid>? Rejected = null, int Resealed = 0)
{
    public static readonly UploadResult NotAllowed = new(UploadOutcome.NotAllowed);
}
