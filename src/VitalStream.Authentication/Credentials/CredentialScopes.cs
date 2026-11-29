// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The scopes of a credential: <c>read:&lt;group&gt;</c> (enforced by the group keys it is given),
/// <c>write:&lt;group&gt;</c> for the group's standard-tier types, <c>write:&lt;type&gt;</c> for one restricted type the
/// owner consented to, and <c>writes:read</c> for the status of its own writes. Blocked types cannot be granted.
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
            if (TypeGroupNames.TryParse(write, out _))
            {
                continue;
            }

            if (write is null || !Vs1TypeGroups.TryGetGroup(write, out _) || WriteTiers.IsBlocked(write) || !WriteTiers.IsRestricted(write))
            {
                return null;
            }

            restricted.Add(write);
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

    /// <summary>The groups a credential with <paramref name="scopes"/> may read.</summary>
    public static IReadOnlyList<TypeGroup> ReadGroups(IEnumerable<string> scopes) =>
        [.. scopes
            .Where(s => s.StartsWith(ReadPrefix, StringComparison.Ordinal))
            .Select(s => TypeGroupNames.TryParse(s[ReadPrefix.Length..], out var group) ? group : (TypeGroup?)null)
            .OfType<TypeGroup>()
            .Distinct()];
}
