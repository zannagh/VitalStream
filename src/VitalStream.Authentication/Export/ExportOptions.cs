// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>Limits of the account export (<c>VitalStream:Export</c>).</summary>
public sealed class ExportOptions
{
    public const string SectionName = "VitalStream:Export";

    /// <summary>Gets or sets how long one export may run; then it ends (the download breaks off) and its snapshot is released.</summary>
    public TimeSpan Deadline { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Gets or sets how many exports an account may start per UTC day.</summary>
    public int DailyExports { get; set; } = 5;
}
