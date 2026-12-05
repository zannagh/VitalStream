// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Client.Crypto;

/// <summary>Which key group each sample type belongs to, from the list the server and the phone read.</summary>
internal static class TypeGroups
{
    private static readonly Lazy<Dictionary<string, string>> Map = new(Load);

    /// <summary>True when the list puts <paramref name="type"/> in a group other than <paramref name="group"/>.</summary>
    /// <remarks>A type the list does not know passes: a newer server may know more types than this package.</remarks>
    public static bool Contradicts(string type, string group) =>
        Map.Value.TryGetValue(type, out var listed) && !string.Equals(listed, group, StringComparison.Ordinal);

    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(TypeGroups).Assembly.GetManifestResourceStream("VitalStream.Client.vs1-type-groups.json")
            ?? throw new InvalidOperationException("The type group list is missing from the package.");
        using var document = JsonDocument.Parse(stream);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in document.RootElement.GetProperty("groups").EnumerateObject())
        {
            foreach (var type in group.Value.EnumerateArray())
            {
                map[type.GetString()!] = group.Name;
            }
        }

        return map;
    }
}
