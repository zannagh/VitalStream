// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// The samples of one type that start in [<see cref="FromUs"/>, <see cref="BeforeUs"/>), newest first. With
/// <see cref="AfterUuid"/> only those after that sample in the same order (older, or the same time and a greater uuid),
/// so a page boundary inside one time never skips or repeats a row. Never prints its values.
/// </summary>
public sealed record SampleQuery(
    string Type, long FromUs = long.MinValue, long BeforeUs = long.MaxValue, long AfterUs = 0, Guid? AfterUuid = null)
{
    public override string ToString() => nameof(SampleQuery);
}
