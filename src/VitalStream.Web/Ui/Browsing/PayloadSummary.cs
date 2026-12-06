// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>The value column of a sample: its number, else what a correlation or a series says, else "No number".</summary>
public static class PayloadSummary
{
    public const string None = "No number";

    public static string Read(string? payload) =>
        SampleValue.Read(payload)?.Text ?? CorrelationSummary.Read(payload) ?? SeriesSummary.Read(payload) ?? None;

    /// <summary>
    /// Whether the payload is a heartbeat series or a workout route (summary or chunk). Their stored content is points
    /// and coordinates: the page shows counts only, never the text.
    /// </summary>
    public static bool HidesContent(string? payload)
    {
        if (payload is null)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("kind", out var kind)
                && kind.ValueKind == JsonValueKind.String
                && kind.GetString() is "series" or "seriesChunk";
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
