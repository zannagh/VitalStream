// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui.Browsing;

/// <summary>The value column of a sample: its number, else what a correlation or a series says, else "No number".</summary>
public static class PayloadSummary
{
    public const string None = "No number";

    public static string Read(string? payload) =>
        SampleValue.Read(payload)?.Text ?? CorrelationSummary.Read(payload) ?? SeriesSummary.Read(payload) ?? None;
}
