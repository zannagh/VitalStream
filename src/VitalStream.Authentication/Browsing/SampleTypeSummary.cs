// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>One sample type an account holds. Never prints its values: they are health metadata.</summary>
public sealed record SampleTypeSummary(string Type, int Count, long FirstStartUs, long LastStartUs)
{
    public override string ToString() => nameof(SampleTypeSummary);
}
