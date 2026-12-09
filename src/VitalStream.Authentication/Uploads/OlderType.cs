// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>A type of samples a group still holds under older epochs, with the oldest start among them (microseconds).</summary>
public sealed record OlderType(string Type, long OldestStartUs)
{
    public override string ToString() => nameof(OlderType);
}
