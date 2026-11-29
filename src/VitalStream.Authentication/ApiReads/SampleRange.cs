// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.ApiReads;

/// <summary>Samples of one type that overlap [<see cref="FromUs"/>, <see cref="ToUs"/>) (microseconds, UTC). Never prints its values.</summary>
public sealed record SampleRange(string Type, long FromUs, long ToUs)
{
    public override string ToString() => nameof(SampleRange);
}
