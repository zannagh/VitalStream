// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// A phone's report on one write: <c>outcome</c> is <c>applied</c> (with <c>sampleUuid</c>, the new sample's UUID, for a
/// create) or <c>rejected</c> (with <c>reason</c>: <c>declined</c>, <c>bad-signature</c>, <c>not-allowed</c>,
/// <c>target-mismatch</c> or <c>failed</c>).
/// </summary>
public sealed record AckRequest(string? Outcome, Guid? SampleUuid, string? Reason)
{
    public override string ToString() => nameof(AckRequest);
}
