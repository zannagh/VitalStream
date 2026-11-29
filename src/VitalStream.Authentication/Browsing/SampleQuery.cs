// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>The samples of one type that start in [<see cref="FromUs"/>, <see cref="BeforeUs"/>). Never prints its values.</summary>
public sealed record SampleQuery(string Type, long FromUs = long.MinValue, long BeforeUs = long.MaxValue)
{
    public override string ToString() => nameof(SampleQuery);
}
