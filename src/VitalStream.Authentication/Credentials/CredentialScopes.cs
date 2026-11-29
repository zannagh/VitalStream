// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The scopes of a credential: <c>read:&lt;group&gt;</c> (enforced by the group keys it is given),
/// <c>write:&lt;group&gt;</c> for the group's standard types only (a group without any cannot be granted),
/// <c>write:&lt;type&gt;</c> for one standard type or one restricted type the owner consented to, and <c>writes:read</c>
/// for the status of its own writes. Blocked types cannot be granted, alone or through a group.
/// </summary>
public static class CredentialScopes
{
    public const string ReadPrefix = "read:";

    public const string WritePrefix = "write:";

    public const string WritesRead = "writes:read";

    private const int MaxEntries = 64;

    /// <summary>The sorted scopes of <paramref name="request"/>; null when it names nothing, or anything unknown, blocked or not consented to.</summary>
    public static string[]? From(CredentialRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reads = request.ReadGroups ?? [];
        var writes = request.Writes ?? [];
        var consented = request.ConsentedRestrictedTypes ?? [];
        if (reads.Count + writes.Count + consented.Count > MaxEntries || reads.Any(r => !TypeGroupNames.TryParse(r, out _)))
        {
            return null;
        }

        var restricted = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var write in writes)
        {
            switch (TierOf(write))
            {
                case WriteGrant.Refused:
                    return null;
                case WriteGrant.Restricted:
                    restricted.Add(write!);
                    break;
            }
        }

        if (!restricted.SetEquals(consented))
        {
            return null;
        }

        var scopes = new SortedSet<string>(StringComparer.Ordinal);
        scopes.UnionWith(reads.Select(r => ReadPrefix + r));
        scopes.UnionWith(writes.Select(w => WritePrefix + w));
        if (request.ReadsOwnWrites)
        {
            scopes.Add(WritesRead);
        }

        return scopes.Count == 0 ? null : [.. scopes];
    }

    /// <summary>
    /// The types a credential with <paramref name="scopes"/> may write: each group scope expanded to its standard types,
    /// plus each single type scope that is not blocked. Sorted.
    /// </summary>
    public static IReadOnlyList<string> WritableTypes(IEnumerable<string> scopes) =>
        [.. scopes
            .Where(s => s.StartsWith(WritePrefix, StringComparison.Ordinal))
            .Select(s => s[WritePrefix.Length..])
            .SelectMany(w => TypeGroupNames.TryParse(w, out _) ? WriteTiers.StandardTypes(w)
                : Vs1TypeGroups.TryGetGroup(w, out _) && !WriteTiers.IsBlocked(w) ? [w] : [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>The groups a credential with <paramref name="scopes"/> may read.</summary>
    public static IReadOnlyList<TypeGroup> ReadGroups(IEnumerable<string> scopes) =>
        [.. scopes
            .Where(s => s.StartsWith(ReadPrefix, StringComparison.Ordinal))
            .Select(s => TypeGroupNames.TryParse(s[ReadPrefix.Length..], out var group) ? group : (TypeGroup?)null)
            .OfType<TypeGroup>()
            .Distinct()];

    private static WriteGrant TierOf(string? write)
    {
        if (write is null)
        {
            return WriteGrant.Refused;
        }

        if (TypeGroupNames.TryParse(write, out _))
        {
            return WriteTiers.StandardTypes(write).Count > 0 ? WriteGrant.Standard : WriteGrant.Refused;
        }

        if (WriteTiers.IsStandard(write))
        {
            return WriteGrant.Standard;
        }

        return Vs1TypeGroups.TryGetGroup(write, out _) && !WriteTiers.IsBlocked(write) && WriteTiers.IsRestricted(write)
            ? WriteGrant.Restricted
            : WriteGrant.Refused;
    }
}
