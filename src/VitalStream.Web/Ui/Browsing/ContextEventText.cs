// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Maps;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// One line for a location point or a device event, from its decrypted payload. The payload comes from a phone, so every
/// field is read defensively and text is cut short; pages show the result encoded, never as markup.
/// </summary>
public static class ContextEventText
{
    /// <summary>The source of the event a phone records at a workout's first route point.</summary>
    public const string WorkoutStart = "workoutStart";

    /// <summary>The source of the event a phone records at a workout's last route point.</summary>
    public const string WorkoutEnd = "workoutEnd";

    public const string Unreadable = "Not readable";

    private const int MaxName = 64;

    public static string Read(string? payload)
    {
        if (payload is null)
        {
            return Unreadable;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Unreadable;
            }

            if (root.TryGetProperty("location", out var location) && location.ValueKind == JsonValueKind.Object)
            {
                return Location(location);
            }

            if (root.TryGetProperty("device", out var device) && device.ValueKind == JsonValueKind.Object)
            {
                return Device(device);
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
        }

        return Unreadable;
    }

    /// <summary>The exact time sealed inside the record, or null when it has none (the envelope's minute is then all there is).</summary>
    public static DateTimeOffset? TimeOf(string? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            foreach (var key in new[] { "location", "device" })
            {
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty(key, out var body) && body.ValueKind == JsonValueKind.Object
                    && body.TryGetProperty("timeMicros", out var micros) && micros.ValueKind == JsonValueKind.Number
                    && micros.TryGetInt64(out var value))
                {
                    return SampleTime.From(value);
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
        }

        return null;
    }

    /// <summary>The position a location record holds, or null when it is none or holds none.</summary>
    public static LocationPoint? PointOf(DecryptedSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (sample.Payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(sample.Payload);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("location", out var location) || location.ValueKind != JsonValueKind.Object
                || !Position(location, out var latitude, out var longitude))
            {
                return null;
            }

            var at = TimeOf(sample.Payload) is { } exact
                ? (exact - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond
                : sample.StartUs;
            var source = Text(location, "source");
            var kind = source is "significantChange" or "visitArrival" or "visitDeparture" or "wifiChange" or "activity" or "regionExit" or WorkoutStart or WorkoutEnd
                ? source
                : "other";
            return new LocationPoint(at, latitude, longitude, Accuracy(location), kind) { Activity = Activity(location), Speed = Speed(location) };
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool Position(JsonElement location, out double latitude, out double longitude)
    {
        longitude = 0;
        return Number(location, "latitude", out latitude) && Number(location, "longitude", out longitude)
            && Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180;
    }

    private static string? Activity(JsonElement location) =>
        Text(location, "activityKind") is { } kind && kind is "walking" or "running" or "cycling" or "driving" ? kind : null;

    private static double? Speed(JsonElement location) =>
        Number(location, "speed", out var speed) && speed >= 0 && speed < 1_000 ? speed : null;

    private static double? Accuracy(JsonElement location) =>
        Number(location, "accuracyMeters", out var meters) && meters >= 0 && meters < 1_000_000 ? meters : null;

    private static string Location(JsonElement location)
    {
        if (!Position(location, out var latitude, out var longitude))
        {
            return Unreadable;
        }

        var accuracy = Accuracy(location) is { } meters
            ? string.Create(CultureInfo.InvariantCulture, $", within {Math.Round(meters)} m")
            : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"Location {latitude:0.00000}, {longitude:0.00000}{accuracy} ({Source(Text(location, "source"))}{Motion(location)})");
    }

    private static string Motion(JsonElement location) =>
        new LocationPoint(0, 0, 0, null, "other") { Activity = Activity(location), Speed = Speed(location) }.Motion;

    private static string Device(JsonElement device)
    {
        var name = Text(device, "event") switch
        {
            "wifiConnected" => "Wi-Fi connected",
            "wifiDisconnected" => "Wi-Fi disconnected",
            "chargingStarted" => "Charging started",
            "chargingStopped" => "Charging stopped",
            _ => null,
        };
        if (name is null)
        {
            return Unreadable;
        }

        var network = Text(device, "network");
        if (network is null)
        {
            return name;
        }

        var isName = device.TryGetProperty("networkIsName", out var flag) && flag.ValueKind == JsonValueKind.True;
        return $"{name}, {(isName ? "network" : "network id")} {network}";
    }

    private static string Source(string? source) => source switch
    {
        "significantChange" => "significant change",
        "visitArrival" => "arrived",
        "visitDeparture" => "left",
        "wifiChange" => "Wi-Fi changed",
        "activity" => "track point",
        "regionExit" => "left the area",
        WorkoutStart => "workout started",
        WorkoutEnd => "workout ended",
        _ => "other",
    };

    private static bool Number(JsonElement element, string name, out double value)
    {
        value = 0;
        return element.TryGetProperty(name, out var found) && found.ValueKind == JsonValueKind.Number
            && found.TryGetDouble(out value) && double.IsFinite(value);
    }

    private static string? Text(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var found) || found.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = found.GetString() ?? string.Empty;
        return text.Length <= MaxName ? text : text[..MaxName] + "…";
    }
}
