// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using VitalStream.Authentication.Credentials;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The server's allow-list of types an API credential may ask to write, loaded from the embedded
/// <c>vs1-writable-types.json</c>, which the iOS app mirrors (the app's own table wins when it applies a write). Types
/// that are not listed are read-only or not supported and are refused. A blocked type (<see cref="WriteTiers.IsBlocked"/>)
/// is never taken from the file, even if it were listed.
/// </summary>
public static class WritableTypes
{
    private const string ResourceName = "VitalStream.Authentication.vs1-writable-types.json";

    private static readonly FrozenDictionary<string, WritableType> Map = Load();

    /// <summary>Gets every writable type.</summary>
    public static IReadOnlyCollection<string> All => Map.Keys;

    public static bool TryGet(string type, [NotNullWhen(true)] out WritableType? writable) =>
        Map.TryGetValue(type, out writable);

    private static FrozenDictionary<string, WritableType> Load()
    {
        using var stream = typeof(WritableTypes).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The writable type list is missing from the assembly.");
        using var document = JsonDocument.Parse(stream);
        var map = new Dictionary<string, WritableType>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("types").EnumerateObject())
        {
            if (WriteTiers.IsBlocked(entry.Name))
            {
                continue;
            }

            map.Add(entry.Name, Parse(entry.Value));
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static WritableType Parse(JsonElement entry)
    {
        var duration = TimeSpan.FromSeconds(entry.GetProperty("maxDurationSeconds").GetInt32());
        return entry.GetProperty("kind").GetString() switch
        {
            "quantity" => new WritableType(
                false,
                entry.GetProperty("unit").GetString(),
                entry.GetProperty("min").GetDouble(),
                entry.GetProperty("max").GetDouble(),
                [],
                duration),
            "category" => new WritableType(
                true,
                null,
                0,
                0,
                [.. entry.GetProperty("values").EnumerateArray().Select(v => v.GetInt32())],
                duration,
                entry.TryGetProperty("needsCycleStart", out var cycleStart) && cycleStart.GetBoolean(),
                entry.TryGetProperty("neverStartsCycle", out var never) ? [.. never.EnumerateArray().Select(v => v.GetInt32())] : null),
            _ => throw new InvalidOperationException("A writable type has an unknown kind."),
        };
    }
}
