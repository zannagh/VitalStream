// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>
/// The samples of one type that start in [<see cref="FromUs"/>, <see cref="BeforeUs"/>) or run into it, either end open
/// when absent.
/// Sent in a body, since type and times are health information. Never prints its values.
/// </summary>
public sealed record SeriesRequest(string? Type, long? FromUs, long? BeforeUs)
{
    public const int MaxTypeChars = 128;

    public bool IsValid =>
        Type is { Length: > 0 and <= MaxTypeChars } && !Type.Contains('\0') && (FromUs ?? long.MinValue) < (BeforeUs ?? long.MaxValue);

    public override string ToString() => nameof(SeriesRequest);
}
