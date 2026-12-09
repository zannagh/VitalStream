// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>The pinned phone's signed word that it uploaded a group's history again under <see cref="GroupEpoch"/>.</summary>
public sealed record HistoryRetireRequest(string? Group, long GroupEpoch, long AtMs, byte[]? Signature)
{
    public override string ToString() => nameof(HistoryRetireRequest);
}
