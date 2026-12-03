// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;

namespace VitalStream.Web.Ui;

/// <summary>
/// The groups that need a tick box of their own before a webhook may deliver them, by name, so a group the catalogue gets
/// later is covered as soon as it exists.
/// </summary>
public static class RestrictedGroups
{
    private static readonly (string Group, string Noun)[] Known =
    [
        ("reproductive", "reproductive health data"),
        ("symptoms", "symptom data"),
        ("routes", "workout routes, which show where I was"),
        ("location", "location points, which show where I was"),
        ("device", "device events (Wi-Fi networks and charging), which show when and where I was"),
    ];

    /// <summary>Gets the restricted groups of the catalogue and what the owner confirms for each.</summary>
    public static IReadOnlyList<(string Group, string Noun)> All { get; } = [.. Known.Where(k => TypeGroupNames.TryParse(k.Group, out _))];

    public static string Field(string group) => "Confirm-" + group;

    /// <summary>The restricted groups ticked in <paramref name="form"/>.</summary>
    public static IReadOnlyList<string> Confirmed(IFormCollection form) => [.. All.Where(r => form[Field(r.Group)] == "yes").Select(r => r.Group)];

    /// <summary>What the first unconfirmed restricted group of <paramref name="groups"/> is, or null.</summary>
    public static string? Unconfirmed(IEnumerable<string> groups, IFormCollection form) =>
        All.Where(r => groups.Contains(r.Group) && form[Field(r.Group)] != "yes").Select(r => r.Noun).FirstOrDefault();
}
