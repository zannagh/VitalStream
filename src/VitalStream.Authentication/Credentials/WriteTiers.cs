// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The safety tier of each type a credential may be granted to write. Blocked types (insulin delivery, medication and
/// dose events, every workout route, and all context data: location points and device events) can never be granted. Restricted types (glucose, blood pressure, carbohydrates,
/// alcohol, every reproductive and cycle type, sexual activity included, and every symptom) are granted only one by one, each named in the owner's
/// consent. All other listed types are standard: granted one by one as <c>write:&lt;type&gt;</c>, or together as
/// <c>write:&lt;group&gt;</c>, which means exactly the group's standard types (<see cref="StandardTypes"/>) and never a
/// blocked or restricted one. The phone keeps its own table and is the authority when the write queue applies a write;
/// this one decides what a credential may be granted.
/// </summary>
public static class WriteTiers
{
    private static readonly HashSet<string> Blocked = new(StringComparer.Ordinal)
    {
        "HKQuantityTypeIdentifierInsulinDelivery",
        "HKMedicationDoseEventTypeIdentifierMedicationDoseEvent",
        "HKClinicalTypeIdentifierMedicationRecord",
    };

    private static readonly HashSet<string> Restricted = new(StringComparer.Ordinal)
    {
        "HKQuantityTypeIdentifierBloodGlucose",
        "HKQuantityTypeIdentifierBloodPressureSystolic",
        "HKQuantityTypeIdentifierBloodPressureDiastolic",
        "HKCorrelationTypeIdentifierBloodPressure",
        "HKQuantityTypeIdentifierDietaryCarbohydrates",
        "HKQuantityTypeIdentifierBloodAlcoholContent",
        "HKQuantityTypeIdentifierNumberOfAlcoholicBeverages",
    };

    /// <summary>Whether a type can never be written: listed above, or in the routes, location or device group (read-only data).</summary>
    public static bool IsBlocked(string type) =>
        Blocked.Contains(type)
        || (Vs1TypeGroups.TryGetGroup(type, out var group) && group is "routes" or "location" or "device");

    /// <summary>Whether a known type is restricted: listed above, or in the reproductive or symptoms group.</summary>
    public static bool IsRestricted(string type) =>
        Restricted.Contains(type)
        || (Vs1TypeGroups.TryGetGroup(type, out var group) && group is "reproductive" or "symptoms");

    /// <summary>Whether a type is listed and neither blocked nor restricted.</summary>
    public static bool IsStandard(string type) => Vs1TypeGroups.TryGetGroup(type, out _) && !IsBlocked(type) && !IsRestricted(type);

    /// <summary>The standard types of <paramref name="group"/>, sorted; empty for a group with none (it cannot be granted).</summary>
    public static IReadOnlyList<string> StandardTypes(string group) =>
        [.. Vs1TypeGroups.GroupByType
            .Where(entry => entry.Value == group && IsStandard(entry.Key))
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal)];
}
