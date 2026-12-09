// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// A group of a phone-keyed account: its current epoch, its live samples still under older epochs, and its newest change
/// number, which a retirement signs.
/// </summary>
public sealed record HistoryGroup(string Group, long GroupEpoch, int OlderSamples, long HighWaterSeq)
{
    public override string ToString() => nameof(HistoryGroup);
}
