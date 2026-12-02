// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Building blocks of every manifest after the first, used inside the caller's transaction: the counter, taken
/// atomically, and the manifest itself, which lists the newest key of each group and carries the key epoch's
/// cross-signature forward (every manifest of a rotated epoch must repeat it).
/// </summary>
public static class ManifestRows
{
    /// <summary>
    /// Takes the next counter, <c>max(counter + 1, unix milliseconds)</c>, but only while the account is still in
    /// <paramref name="keyEpoch"/> with <paramref name="identityPublicKey"/>; null otherwise. The update also locks the
    /// account's row until the transaction ends, so concurrent key changes of one account run one after the other.
    /// </summary>
    public static async Task<long?> NextCounterAsync(
        VitalStreamDbContext context,
        Guid userId,
        int keyEpoch,
        byte[] identityPublicKey,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var counters = await context.Database.SqlQuery<long>(
                $"""
                UPDATE users SET manifest_counter = GREATEST(manifest_counter + 1, {now.ToUnixTimeMilliseconds()})
                WHERE id = {userId} AND key_epoch = {keyEpoch} AND identity_public_key = {identityPublicKey}
                RETURNING manifest_counter AS "Value"
                """)
            .ToListAsync(cancellationToken);
        return counters.Count == 1 ? counters[0] : null;
    }

    /// <summary>
    /// The manifest for <paramref name="counter"/>: the newest key of each group in <paramref name="groupKeys"/>, and
    /// the cross-signature of <paramref name="stored"/> when that is a manifest of the same key epoch. The context groups
    /// are listed only if <paramref name="stored"/> lists them (or <paramref name="contextData"/> says so).
    /// </summary>
    public static KeyManifest Build(
        User user,
        long counter,
        byte[] queueSigningPublicKey,
        IEnumerable<GroupKey> groupKeys,
        KeyManifest? stored,
        bool? contextData = null)
    {
        var carried = stored is not null && stored.KeyEpoch == user.KeyEpoch ? stored : null;

        // The context state comes from the signed manifest being replaced, never from the database flag, which a database
        // writer could set: only the owner's switch (<paramref name="contextData"/>) changes it.
        var listsContext = contextData ?? carried?.Groups.Any(g => Context.ContextData.IsContextGroup(g.Group)) ?? false;

        // Context groups (location, device) are listed only while the owner has context data on: the signed manifest is
        // the switch the phone and the server's anchor check, so a database writer cannot turn it on.
        var groups = groupKeys
            .Where(g => listsContext || !Context.ContextData.IsContextGroup(TypeGroupNames.NameOf(g.Group)))
            .GroupBy(g => g.Group)
            .Select(g => g.MaxBy(k => k.GroupEpoch)!)
            .Select(g => new ManifestGroupKey(TypeGroupNames.NameOf(g.Group), g.GroupEpoch, g.PublicKey))
            .OrderBy(g => g.Group, StringComparer.Ordinal)
            .ToList();
        return new KeyManifest(
            user.Id,
            user.KeyEpoch,
            counter,
            user.IdentityPublicKey!,
            queueSigningPublicKey,
            groups,
            carried?.PreviousIdentityPublicKey,
            carried?.PreviousIdentitySignature,
            carried?.ForCause ?? false);
    }

    /// <summary>The stored manifest, or null when the account has none.</summary>
    public static KeyManifest? Stored(User user) => user.Manifest is null ? null : ManifestSigner.Decode(user.Manifest);
}
