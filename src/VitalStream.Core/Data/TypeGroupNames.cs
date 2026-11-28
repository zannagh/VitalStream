// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Frozen;
using VitalStream.Core.Entities;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Core.Data;

/// <summary>
/// The name of each <see cref="TypeGroup"/>, taken from the crypto suite's type group map, which is the single source. The
/// name is stored in the database and bound into the encryption, so both must be the same string.
/// </summary>
public static class TypeGroupNames
{
    private static readonly FrozenDictionary<string, TypeGroup> ByName = Load();

    private static readonly FrozenDictionary<TypeGroup, string> ByGroup =
        ByName.ToFrozenDictionary(pair => pair.Value, pair => pair.Key);

    public static string NameOf(TypeGroup group) => ByGroup[group];

    /// <summary>The group with exactly this name (ordinal), or false.</summary>
    public static bool TryParse(string? name, out TypeGroup group)
    {
        group = default;
        return name is not null && ByName.TryGetValue(name, out group);
    }

    /// <summary>The group with exactly this name; the comparison is ordinal.</summary>
    public static TypeGroup Parse(string name) => ByName.TryGetValue(name, out var group)
        ? group
        : throw new ArgumentException("Not a type group name.", nameof(name));

    // Case is ignored only here, to pair each name of the map with its enum member. The map's spelling is what counts.
    private static FrozenDictionary<string, TypeGroup> Load()
    {
        var byName = Vs1TypeGroups.Groups.ToDictionary(
            name => name,
            name => Enum.Parse<TypeGroup>(name, ignoreCase: true),
            StringComparer.Ordinal);
        if (!byName.Values.ToHashSet().SetEquals(Enum.GetValues<TypeGroup>()) || byName.Count != Enum.GetValues<TypeGroup>().Length)
        {
            throw new InvalidOperationException("The TypeGroup members and the type group map do not match.");
        }

        return byName.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
