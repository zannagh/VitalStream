// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>The history of a phone-keyed account as the pinned phone sees it: the key epoch and each listed group.</summary>
public sealed record HistoryStatus(long KeyEpoch, IReadOnlyList<HistoryGroup> Groups)
{
    public override string ToString() => nameof(HistoryStatus);
}
