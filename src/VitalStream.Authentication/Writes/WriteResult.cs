// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>The outcome of a write request and, when queued or repeated, the write.</summary>
public sealed record WriteResult(WriteOutcome Outcome, QueuedWrite? Write)
{
    public static WriteResult Of(WriteOutcome outcome) => new(outcome, null);

    public override string ToString() => nameof(WriteResult);
}
