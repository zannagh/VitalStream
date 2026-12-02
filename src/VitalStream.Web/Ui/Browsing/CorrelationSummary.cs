// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text.Json;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// What a correlation payload (blood pressure, food) shows in the value column: blood pressure as
/// <c>systolic/diastolic unit</c>, anything else as the number of member samples it holds. The text is whatever the
/// device sealed, so only finite numbers and a short unit are ever taken from it; a payload that is not a correlation
/// with members has no summary.
/// </summary>
public static class CorrelationSummary
{
    private const string Systolic = "HKQuantityTypeIdentifierBloodPressureSystolic";

    private const string Diastolic = "HKQuantityTypeIdentifierBloodPressureDiastolic";

    private const int MaxUnitChars = 32;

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
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String || kind.GetString() != "correlation"
                || !root.TryGetProperty("members", out var members) || members.ValueKind != JsonValueKind.Array
                || members.GetArrayLength() == 0)
            {
                return null;
            }

            return Pressure(members) ?? Count(root, members);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static string? Pressure(JsonElement members)
    {
        var systolic = Member(members, Systolic);
        var diastolic = Member(members, Diastolic);
        if (systolic is null || diastolic is null)
        {
            return null;
        }

        var unit = systolic.Value.Unit.Length == 0 || systolic.Value.Unit.Length > MaxUnitChars ? string.Empty : " " + systolic.Value.Unit;
        return SampleValue.Format(systolic.Value.Number) + "/" + SampleValue.Format(diastolic.Value.Number) + unit;
    }

    private static (double Number, string Unit)? Member(JsonElement members, string type)
    {
        foreach (var member in members.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.Object
                && member.TryGetProperty("type", out var named) && named.ValueKind == JsonValueKind.String && named.GetString() == type
                && member.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetDouble(out var number) && double.IsFinite(number))
            {
                var unit = member.TryGetProperty("unit", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()! : string.Empty;
                return (number, unit);
            }
        }

        return null;
    }

    private static string Count(JsonElement root, JsonElement members)
    {
        var omitted = root.TryGetProperty("membersOmitted", out var extra) && extra.ValueKind == JsonValueKind.Number
            && extra.TryGetInt32(out var n) && n > 0 ? n : 0;
        var total = (long)members.GetArrayLength() + omitted;
        return string.Create(CultureInfo.InvariantCulture, $"{total} {(total == 1 ? "member" : "members")}");
    }
}
