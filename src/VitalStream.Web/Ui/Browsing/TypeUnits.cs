// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Writes;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The unit of each type, as its newest sample stores it: the one the phone uploaded, which the value beside it in the
/// table and the chart is in. It is not always the unit the write catalogue takes (<c>test/vectors/upload-units.json</c>
/// lists both). It is sealed inside the payload, so no list of types has it. A type whose newest sample carries no number with a unit (a category, a workout, one that does not open) has none.
/// The text comes from a phone: shown encoded. Never log it.
/// </summary>
public static class TypeUnits
{
    /// <summary>
    /// What to say beside a unit that reads wrongly alone: the phone stores a percentage as a "count" between 0 and 1.
    /// Known for the types the write catalogue gives in percent; null otherwise.
    /// </summary>
    public static string? Note(string type, string unit) =>
        unit == "count" && WritableTypes.TryGet(type, out var writable) && writable.Unit == "%" ? "(a fraction: 1 = 100 %)" : null;

    public static IReadOnlyDictionary<string, string> From(IReadOnlyDictionary<string, DecryptedSample> newest)
    {
        ArgumentNullException.ThrowIfNull(newest);
        return newest
            .Select(n => (Type: n.Key, SampleValue.Read(n.Value.Payload)?.Unit))
            .Where(n => !string.IsNullOrWhiteSpace(n.Unit))
            .ToDictionary(n => n.Type, n => n.Unit!, StringComparer.Ordinal);
    }
}
