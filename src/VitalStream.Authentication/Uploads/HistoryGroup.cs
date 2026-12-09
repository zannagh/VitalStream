// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>A group of a phone-keyed account: its current epoch, and its live samples still under older epochs.</summary>
public sealed record HistoryGroup(string Group, long GroupEpoch, int OlderSamples)
{
    public override string ToString() => nameof(HistoryGroup);
}
