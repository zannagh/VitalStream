// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The number a payload carries, when it has one. The payload format is not fixed and the text is whatever the device
/// sealed, so anything but a JSON object with a finite numeric <c>value</c> simply has no number.
/// </summary>
public sealed record SampleValue(double Number, string Unit)
{
    private const int MaxUnitChars = 32;

    public string Text => Format(Number) + (Unit.Length == 0 ? string.Empty : " " + Unit);

    public static string Format(double number) => number.ToString("0.######", CultureInfo.InvariantCulture);

    public static SampleValue? Read(string? payload)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Number
                || !value.TryGetDouble(out var number)
                || !double.IsFinite(number))
            {
                return null;
            }

            var unit = root.TryGetProperty("unit", out var named) && named.ValueKind == JsonValueKind.String
                ? named.GetString()!
                : string.Empty;
            return new SampleValue(number, unit.Length > MaxUnitChars ? string.Empty : unit);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public override string ToString() => nameof(SampleValue);
}
