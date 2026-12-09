// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The scopes of a credential: <c>read:&lt;group&gt;</c> (enforced by the group keys it is given),
/// <c>write:&lt;group&gt;</c> for the group's standard types that the allow-list can write (a group without any cannot
/// be granted), <c>write:&lt;type&gt;</c> for one allow-listed standard type or one restricted type the owner consented to, and <c>writes:read</c>
/// for the status of its own writes. Blocked types cannot be granted, alone or through a group.
/// </summary>
public static class CredentialScopes
{
    public const string ReadPrefix = "read:";

    public const string WritePrefix = "write:";

    public const string WritesRead = "writes:read";

    /// <summary>
    /// <c>hook:&lt;group&gt;</c>: the groups a webhook's key material covers. Only <c>Webhooks</c> code makes these
    /// (<see cref="From"/> never does), and a credential that has one never authenticates an API request.
    /// </summary>
    public const string HookPrefix = "hook:";

    /// <summary><c>grant:&lt;group&gt;</c>: a group a management key may give to webhooks. Never made by <see cref="From"/>.</summary>
    public const string GrantPrefix = "grant:";

    /// <summary>A management key may make and change webhooks.</summary>
    public const string ManageWebhooks = "manage:webhooks";

    /// <summary>A management key may read delivery logs.</summary>
    public const string ReadDeliveries = "read:deliveries";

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

        // Location and device data show where and when the owner was: a key for them needs the same confirmation the web asks for.
        var confirmedReads = request.ConfirmedReadGroups ?? [];
        if (reads.Any(r => Context.ContextData.IsContextGroup(r) && !confirmedReads.Contains(r)))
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
    /// The types a credential with <paramref name="scopes"/> may write: each group scope expanded to its standard types
    /// that the allow-list can write, plus each single type scope that is on the allow-list. Sorted.
    /// </summary>
    public static IReadOnlyList<string> WritableTypes(IEnumerable<string?> scopes) =>
        [.. scopes
            .Where(s => s?.StartsWith(WritePrefix, StringComparison.Ordinal) == true)
            .Select(s => s![WritePrefix.Length..])
            .SelectMany(w => TypeGroupNames.TryParse(w, out _) ? GroupTypes(w) : IsWritable(w) ? [w] : [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>The standard types of <paramref name="group"/> that the allow-list can write; what <c>write:&lt;group&gt;</c> means.</summary>
    public static IReadOnlyList<string> GroupTypes(string group) => [.. WriteTiers.StandardTypes(group).Where(IsWritable)];

    /// <summary>The groups a credential with <paramref name="scopes"/> may read.</summary>
    public static IReadOnlyList<TypeGroup> ReadGroups(IEnumerable<string?> scopes) => Groups(scopes, ReadPrefix);

    public static bool IsHook(IEnumerable<string?> scopes) => scopes.Any(s => s?.StartsWith(HookPrefix, StringComparison.Ordinal) == true);

    /// <summary>The groups a webhook with <paramref name="scopes"/> delivers.</summary>
    public static IReadOnlyList<TypeGroup> HookGroups(IEnumerable<string?> scopes) => Groups(scopes, HookPrefix);

    /// <summary>The groups a management key may hand out.</summary>
    public static IReadOnlyList<TypeGroup> GrantGroups(IEnumerable<string?> scopes) => Groups(scopes, GrantPrefix);

    /// <summary>Whether this is a management key: it reads no data, and only the webhook management API accepts it.</summary>
    public static bool IsManagement(IEnumerable<string?> scopes) =>
        scopes.Any(s => s?.StartsWith(GrantPrefix, StringComparison.Ordinal) == true || s is ManageWebhooks or ReadDeliveries);

    /// <summary>
    /// Whether the move to phone keys may pause this credential for the phone to re-approve: a reader or a webhook key,
    /// with a receiver key, no write and no management scope. Write clients and management keys are made again instead.
    /// </summary>
    public static bool IsReapprovable(IReadOnlyCollection<string?> scopes, byte[]? publicKey) =>
        publicKey is not null && !IsManagement(scopes) && AllGroups(scopes).Count > 0
        && !scopes.Any(s => s?.StartsWith(WritePrefix, StringComparison.Ordinal) == true || s == WritesRead);

    /// <summary>
    /// Whether this is a write client of a phone-keyed account: it has a signing key, writes whole groups (their standard
    /// types) and nothing else, so the phone's write grant, which names groups, says exactly what it may write.
    /// </summary>
    public static bool IsPhoneWriter(IReadOnlyCollection<string?> scopes, byte[]? signingKey) =>
        signingKey is not null && scopes.Count > 0
        && scopes.All(s => s?.StartsWith(WritePrefix, StringComparison.Ordinal) == true && TypeGroupNames.TryParse(s[WritePrefix.Length..], out _));

    /// <summary>The groups a write client may write whole: its <c>write:&lt;group&gt;</c> scopes.</summary>
    public static IReadOnlyList<TypeGroup> WriteGroups(IEnumerable<string?> scopes) => Groups(scopes, WritePrefix);

    /// <summary>Every group whose keys a credential with <paramref name="scopes"/> is given, of whatever kind it is. A management key
    /// that only reads logs is given none: its groups say which webhooks it sees.</summary>
    public static IReadOnlyList<TypeGroup> AllGroups(IReadOnlyCollection<string?> scopes) =>
        [.. ReadGroups(scopes).Union(HookGroups(scopes)).Union(scopes.Contains(ManageWebhooks) ? GrantGroups(scopes) : [])];

    private static IReadOnlyList<TypeGroup> Groups(IEnumerable<string?> scopes, string prefix) =>
        [.. scopes
            .Where(s => s?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .Select(s => TypeGroupNames.TryParse(s![prefix.Length..], out var group) ? group : (TypeGroup?)null)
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
            return GroupTypes(write).Count > 0 ? WriteGrant.Standard : WriteGrant.Refused;
        }

        if (!IsWritable(write))
        {
            return WriteGrant.Refused;
        }

        return WriteTiers.IsRestricted(write) ? WriteGrant.Restricted : WriteGrant.Standard;
    }

    // On the allow-list (which never holds a blocked type), so a grant or a consent never names a write that cannot happen.
    private static bool IsWritable(string type) => !WriteTiers.IsBlocked(type) && Writes.WritableTypes.TryGet(type, out _);
}
