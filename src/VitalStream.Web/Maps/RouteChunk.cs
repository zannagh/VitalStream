// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Web.Maps;

/// <summary>
/// The points of one chunk of a workout route (<c>"kind":"seriesChunk"</c>), each
/// <c>[seconds, latitude, longitude, altitude, accuracy]</c>. <see cref="Unreadable"/> counts rows without a usable
/// position. The text is whatever the device sealed: anything else is no chunk. Never prints its values.
/// </summary>
public sealed record RouteChunk(Guid Series, long Index, IReadOnlyList<RoutePoint> Points, int Unreadable)
{
    /// <summary>The latest time a point may have after its route's start: a week, longer than any workout.</summary>
    public const double MaxSeconds = 7 * 24 * 3600;

    /// <summary>How long before its route's start a fix may be: a phone may keep one recorded just before.</summary>
    public const double MaxLeadSeconds = 10 * 60;

    public static RouteChunk? Read(string? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String
                || kind.GetString() != "seriesChunk" || !root.TryGetProperty("chunk", out var chunk) || chunk.ValueKind != JsonValueKind.Object
                || !chunk.TryGetProperty("series", out var series) || series.ValueKind != JsonValueKind.String || !series.TryGetGuid(out var seriesId)
                || !chunk.TryGetProperty("index", out var index) || !index.TryGetInt64(out var at) || at < 0
                || !chunk.TryGetProperty("points", out var rows) || rows.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var points = rows.EnumerateArray().Select(PointOf).ToList();
            return new RouteChunk(seriesId, at, [.. points.OfType<RoutePoint>()], points.Count(p => p is null));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The <c>series.chunks</c> and <c>series.omitted</c> of a route's summary record, or null.</summary>
    public static (long Chunks, long Omitted)? SummaryOf(string? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
                && kind.GetString() == "series" && root.TryGetProperty("series", out var series) && series.ValueKind == JsonValueKind.Object
                && Whole(series, "chunks") is { } chunks
                ? (chunks, Whole(series, "omitted") ?? 0)
                : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public override string ToString() => nameof(RouteChunk);

    private static RoutePoint? PointOf(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 3
            || row[0].ValueKind != JsonValueKind.Number || row[1].ValueKind != JsonValueKind.Number || row[2].ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var (seconds, latitude, longitude) = (row[0].GetDouble(), row[1].GetDouble(), row[2].GetDouble());
        return seconds is >= -MaxLeadSeconds and <= MaxSeconds && latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180
            ? new RoutePoint(seconds, latitude, longitude)
            : null;
    }

    private static long? Whole(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number >= 0
            ? number
            : null;
}
