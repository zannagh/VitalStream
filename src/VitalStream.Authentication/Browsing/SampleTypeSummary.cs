// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// One sample type an account holds, with when its newest sample arrived (a type whose uploads stalled keeps an old
/// time there). Never prints its values: they are health metadata.
/// </summary>
public sealed record SampleTypeSummary(string Type, int Count, long FirstStartUs, long LastStartUs, DateTimeOffset LastUploadedAt)
{
    public override string ToString() => nameof(SampleTypeSummary);
}
