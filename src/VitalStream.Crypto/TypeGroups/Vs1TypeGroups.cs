// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace VitalStream.Crypto.TypeGroups;

/// <summary>
/// The sample type to key group map, loaded from the embedded <c>vs1-type-groups.json</c> that the iOS client
/// mirrors. A type that is not listed has no group, so nothing can be sealed or opened for it.
/// </summary>
public static class Vs1TypeGroups
{
    private const string ResourceName = "VitalStream.Crypto.vs1-type-groups.json";

    private static readonly (FrozenDictionary<string, string> GroupByType, FrozenSet<string> Groups) Map = Load();

    /// <summary>Gets every key group, including groups without types yet.</summary>
    public static IReadOnlySet<string> Groups => Map.Groups;

    /// <summary>Gets every listed type with its group.</summary>
    public static IReadOnlyDictionary<string, string> GroupByType => Map.GroupByType;

    public static bool TryGetGroup(string type, [NotNullWhen(true)] out string? group) =>
        Map.GroupByType.TryGetValue(type, out group);

    private static (FrozenDictionary<string, string> GroupByType, FrozenSet<string> Groups) Load()
    {
        using var stream = typeof(Vs1TypeGroups).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The type group map is missing from the assembly.");
        using var document = JsonDocument.Parse(stream);
        var groupByType = new Dictionary<string, string>(StringComparer.Ordinal);
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in document.RootElement.GetProperty("groups").EnumerateObject())
        {
            groups.Add(group.Name);
            foreach (var type in group.Value.EnumerateArray())
            {
                if (!groupByType.TryAdd(type.GetString()!, group.Name))
                {
                    throw new InvalidOperationException("A sample type is listed in two groups.");
                }
            }
        }

        return (groupByType.ToFrozenDictionary(StringComparer.Ordinal), groups.ToFrozenSet(StringComparer.Ordinal));
    }
}
