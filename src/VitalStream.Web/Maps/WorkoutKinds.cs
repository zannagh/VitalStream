// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Web.Maps;

/// <summary>
/// The kind of a workout payload (<c>"kind":"workout"</c>, <c>workoutActivityType</c>, HealthKit's raw value) as a
/// fixed word: the kinds a route is usually recorded for, else "Workout". Null for any other payload.
/// </summary>
public static class WorkoutKinds
{
    private static readonly Dictionary<long, string> Names = new()
    {
        [13] = "Cycling",
        [24] = "Hiking",
        [31] = "Paddling",
        [35] = "Rowing",
        [37] = "Running",
        [38] = "Sailing",
        [46] = "Swimming",
        [52] = "Walking",
        [60] = "Cross-country skiing",
        [61] = "Downhill skiing",
        [70] = "Wheelchair walk",
        [71] = "Wheelchair run",
    };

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
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String
                || kind.GetString() != "workout")
            {
                return null;
            }

            return root.TryGetProperty("workoutActivityType", out var type) && type.ValueKind == JsonValueKind.Number
                && type.TryGetInt64(out var raw) && Names.TryGetValue(raw, out var name)
                ? name
                : "Workout";
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
