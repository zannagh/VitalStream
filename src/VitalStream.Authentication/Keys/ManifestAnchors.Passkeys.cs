// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>Removed passkeys, kept in the anchor file outside Postgres.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// How long a removal is remembered once its row is gone from the database: longer than any backup is kept (docs/restore.md),
    /// so a restore cannot bring the passkey back. A restore of an older backup could; docs/phone-keys.md says so.
    /// </summary>
    public static readonly TimeSpan PasskeyRemovalMemory = TimeSpan.FromDays(400);

    /// <summary>
    /// Records that the passkey is removed; call before its row is deleted. Removals older than
    /// <see cref="PasskeyRemovalMemory"/> whose rows are gone (<paramref name="stillInDatabase"/> lists the rows there) are
    /// forgotten with the same write. Throws <see cref="IOException"/> when the file cannot be written durably, so a removal
    /// is never reported that the anchor does not hold.
    /// </summary>
    public void RemovePasskey(Guid userId, Guid passkeyId, DateTimeOffset now, IReadOnlyCollection<Guid> stillInDatabase) =>
        ChangeOrAdd(
            userId,
            _ => true,
            entry =>
            {
                foreach (var old in entry.RemovedPasskeys
                    .Where(e => e.Value + PasskeyRemovalMemory < now && !stillInDatabase.Contains(e.Key)).Select(e => e.Key).ToList())
                {
                    entry.RemovedPasskeys.Remove(old);
                }

                entry.RemovedPasskeys.TryAdd(passkeyId, now);
            });

    /// <summary>Whether the owner removed this passkey.</summary>
    public bool IsPasskeyRemoved(Guid userId, Guid passkeyId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.RemovedPasskeys.ContainsKey(passkeyId) == true;
        }
    }
}
