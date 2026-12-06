// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;
using VitalStream.Authentication.Browsing;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// Readable names for sample types and their groups. Only for showing: forms and queries keep the stored identifier. A
/// type without a name of its own gets its identifier without Apple's prefix, as words.
/// </summary>
public static partial class TypeNames
{
    private const string OtherGroup = "Other";

    private static readonly string[] Prefixes =
        ["HKQuantityTypeIdentifier", "HKCategoryTypeIdentifier", "HKCorrelationTypeIdentifier", "HKDataTypeIdentifier", "VitalStreamContext"];

    private static readonly string[] Common =
        ["HKQuantityTypeIdentifierHeartRate", "HKQuantityTypeIdentifierStepCount", "HKQuantityTypeIdentifierActiveEnergyBurned"];

    private static readonly Dictionary<string, string> Own = new(StringComparer.Ordinal)
    {
        ["AppleExerciseTime"] = "Exercise time",
        ["AppleMoveTime"] = "Move time",
        ["AppleSleepingBreathingDisturbances"] = "Breathing disturbances in sleep",
        ["AppleSleepingWristTemperature"] = "Wrist temperature in sleep",
        ["AppleStandHour"] = "Stand hours",
        ["AppleStandTime"] = "Stand time",
        ["AppleWalkingSteadiness"] = "Walking steadiness",
        ["AppleWalkingSteadinessEvent"] = "Walking steadiness event",
        ["BasalEnergyBurned"] = "Resting energy",
        ["ActiveEnergyBurned"] = "Active energy",
        ["BodyMass"] = "Weight",
        ["BodyMassIndex"] = "Body mass index (BMI)",
        ["DietaryFatTotal"] = "Fat, total",
        ["DietaryFatSaturated"] = "Fat, saturated",
        ["DietaryFatMonounsaturated"] = "Fat, monounsaturated",
        ["DietaryFatPolyunsaturated"] = "Fat, polyunsaturated",
        ["DietaryEnergyConsumed"] = "Energy eaten",
        ["DistanceWalkingRunning"] = "Walking and running distance",
        ["ForcedExpiratoryVolume1"] = "Forced expiratory volume (FEV1)",
        ["HeartRateVariabilitySDNN"] = "Heart rate variability (SDNN)",
        ["OxygenSaturation"] = "Blood oxygen",
        ["SleepAnalysis"] = "Sleep",
        ["StepCount"] = "Steps",
        ["UVExposure"] = "UV exposure",
        ["VO2Max"] = "Cardio fitness (VO2 max)",
        ["DietaryVitaminA"] = "Vitamin A",
        ["DietaryVitaminB6"] = "Vitamin B6",
        ["DietaryVitaminB12"] = "Vitamin B12",
        ["DietaryVitaminC"] = "Vitamin C",
        ["DietaryVitaminD"] = "Vitamin D",
        ["DietaryVitaminE"] = "Vitamin E",
        ["DietaryVitaminK"] = "Vitamin K",
        ["Wifi"] = "Wi-Fi",
        ["HKWorkoutTypeIdentifier"] = "Workouts",
        ["HKWorkoutRouteTypeIdentifier"] = "Workout routes",
        ["VitalStreamSummaryActivity"] = "Hourly summaries of activity",
        ["VitalStreamSummaryBody"] = "Hourly summaries of body measurements",
        ["VitalStreamSummaryVitals"] = "Hourly summaries of vitals",
        ["VitalStreamSummarySleep"] = "Hourly summaries of sleep",
        ["VitalStreamSummaryNutrition"] = "Hourly summaries of nutrition",
        ["VitalStreamSummaryReproductive"] = "Hourly summaries of reproductive health",
    };

    public static string For(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var prefix = Prefixes.FirstOrDefault(p => type.StartsWith(p, StringComparison.Ordinal) && type.Length > p.Length);
        var rest = prefix is null ? type : type[prefix.Length..];
        if (Own.TryGetValue(rest, out var name))
        {
            return name;
        }

        if (prefix is null)
        {
            return type;
        }

        if (rest.StartsWith("Dietary", StringComparison.Ordinal) && rest.Length > "Dietary".Length)
        {
            rest = rest["Dietary".Length..];
        }

        var words = WordStart().Replace(rest, " ");
        return words[..1].ToUpperInvariant() + words[1..].ToLowerInvariant();
    }

    /// <summary>The group a type is listed under, as a heading.</summary>
    public static string GroupOf(string type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Vs1TypeGroups.TryGetGroup(type, out var group) ? group[..1].ToUpperInvariant() + group[1..] : OtherGroup;
    }

    /// <summary>The type the data page opens with: a common one if the account has it, else the last one uploaded.</summary>
    public static string FirstToShow(IReadOnlyList<SampleTypeSummary> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        return Common.FirstOrDefault(c => types.Any(t => t.Type == c)) ?? types.MaxBy(t => t.LastUploadedAt)!.Type;
    }

    /// <summary>How long ago something was, in the largest whole unit.</summary>
    public static string Ago(TimeSpan age) => age switch
    {
        _ when age < TimeSpan.FromMinutes(1) => "just now",
        _ when age < TimeSpan.FromHours(1) => Count((int)age.TotalMinutes, "minute"),
        _ when age < TimeSpan.FromDays(1) => Count((int)age.TotalHours, "hour"),
        _ => Count((int)age.TotalDays, "day"),
    };

    private static string Count(int number, string unit) => number == 1 ? $"1 {unit} ago" : $"{number} {unit}s ago";

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordStart();
}
