// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The unit of each type, as its newest sample names it: the unit is sealed inside the payload, so no list of types has
/// it. A type whose newest sample carries no number with a unit (a category, a workout, one that does not open) has none.
/// The text comes from a phone: shown encoded. Never log it.
/// </summary>
public static class TypeUnits
{
    public static IReadOnlyDictionary<string, string> From(IReadOnlyDictionary<string, DecryptedSample> newest)
    {
        ArgumentNullException.ThrowIfNull(newest);
        return newest
            .Select(n => (Type: n.Key, SampleValue.Read(n.Value.Payload)?.Unit))
            .Where(n => !string.IsNullOrWhiteSpace(n.Unit))
            .ToDictionary(n => n.Type, n => n.Unit!, StringComparer.Ordinal);
    }
}
