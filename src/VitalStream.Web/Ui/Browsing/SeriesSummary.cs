// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// What a heartbeat-series or workout-route payload shows in the value column: for the series record its point count
/// and chunks (and what was left out or could not be read), for a chunk its position and point count. Counts only: no
/// point, no coordinate, no map. The text is whatever the device sealed, so only whole non-negative numbers are taken
/// from it; anything else has no summary.
/// </summary>
public static class SeriesSummary
{
    public static string? Read(string? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return kind.GetString() switch
            {
                "series" => Record(root),
                "seriesChunk" => Chunk(root),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string? Record(JsonElement root)
    {
        if (!root.TryGetProperty("series", out var series) || series.ValueKind != JsonValueKind.Object
            || Whole(series, "count") is not { } count || Whole(series, "chunks") is not { } chunks)
        {
            return null;
        }

        var text = Plural(count, "point") + (series.TryGetProperty("incomplete", out var incomplete) && incomplete.ValueKind == JsonValueKind.True
            ? ", not read"
            : " in " + Plural(chunks, "chunk"));
        return Whole(series, "omitted") is > 0 and var omitted ? text + ", " + omitted.ToString(CultureInfo.InvariantCulture) + " left out" : text;
    }

    private static string? Chunk(JsonElement root)
    {
        if (!root.TryGetProperty("chunk", out var chunk) || chunk.ValueKind != JsonValueKind.Object
            || Whole(chunk, "index") is not { } index
            || !chunk.TryGetProperty("points", out var points) || points.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return string.Create(CultureInfo.InvariantCulture, $"chunk {index + 1}: ") + Plural(points.GetArrayLength(), "point");
    }

    private static long? Whole(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number >= 0
            ? number
            : null;

    private static string Plural(long count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
}
