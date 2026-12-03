// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// What a read of a range collected. It goes newest first, ending with the samples that started before the range, so when <see cref="Stop"/> is not
/// <see cref="SampleRangeStop.None"/>, the samples older than <see cref="OldestReadUs"/> were left out, and possibly
/// some that start at that very time. Never prints its values.
/// </summary>
/// <typeparam name="T">The collection the read filled.</typeparam>
public sealed record SampleRangeRead<T>(T Collected, int Rows, SampleRangeStop Stop, long? OldestReadUs)
{
    public override string ToString() => nameof(SampleRangeRead<T>);
}
