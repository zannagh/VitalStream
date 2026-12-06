// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>
/// A sample type with stored samples: when its earliest sample starts, its latest one ends, and its newest one starts
/// (microseconds, UTC).
/// </summary>
public sealed record ApiTypeSpan(string Type, string Group, long EarliestStartUs, long LatestEndUs, long LatestStartUs)
{
    public override string ToString() => nameof(ApiTypeSpan);
}
