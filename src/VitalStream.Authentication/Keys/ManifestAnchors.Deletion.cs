// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The account deletion as the anchor records it, written like the reset: a request is an intent before its
/// transaction commits and confirmed after; only a confirmed request counts, so a due time set in the database alone
/// deletes nothing. Cancelling only takes a right away and is written first. Unlike a reset, a deletion is never due
/// without a request recorded here, also for an account that has nothing anchored (one that was never set up): the
/// entry is created for it.
/// </summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Records a deletion request at <paramref name="at"/> as an intent. Call before its transaction commits, with the
    /// account row locked: an earlier intent still there then belongs to an attempt that did not commit, and is replaced.
    /// </summary>
    public void IntendDeleteRequest(Guid userId, DateTimeOffset at) =>
        ChangeOrAdd(userId, entry => entry.DeleteRequestedAt is null, entry => entry.DeleteRequestIntent = at);

    /// <summary>Makes a request intent the account's deletion request. Call after its transaction committed.</summary>
    public void ConfirmDeleteRequest(Guid userId, DateTimeOffset at) =>
        Change(userId, entry => entry.DeleteRequestIntent == at, entry => (entry.DeleteRequestedAt, entry.DeleteRequestIntent) = (at, null));

    /// <summary>Forgets a requested deletion. Call first, before the database.</summary>
    public void CancelDelete(Guid userId) =>
        Change(
            userId,
            entry => entry.DeleteRequestedAt is not null || entry.DeleteRequestIntent is not null,
            entry => (entry.DeleteRequestedAt, entry.DeleteRequestIntent) = (null, null));

    /// <summary>Whether a deletion request, confirmed, still an intent or being carried out, is recorded for the account.</summary>
    public bool HasDeleteRequest(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry
                && (entry.DeleteRequestedAt is not null || entry.DeleteRequestIntent is not null || entry.DeleteCarryingOut is not null);
        }
    }

    /// <summary>
    /// When the account's deletion is due as the anchor records it (its request, confirmed or still an intent, plus
    /// <paramref name="delay"/>), or null when none is recorded. This, not the database column, is what pages, the notice
    /// feed and the worker go by; the column is kept for display only.
    /// </summary>
    public DateTimeOffset? DeleteDueAt(Guid userId, TimeSpan delay)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry && (entry.DeleteRequestedAt ?? entry.DeleteRequestIntent) is { } requested
                ? requested + delay
                : null;
        }
    }

    /// <summary>Whether the anchor holds a manifest (committed or proposed) for the account, so the account has keys.</summary>
    public bool HasAnchoredKeys(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry && (entry.Committed is not null || entry.Pending.Count > 0);
        }
    }

    /// <summary>
    /// Whether the deletion may be carried out now: not while the anchor file is lost, and only once a request committed
    /// through this server is at least <paramref name="delay"/> old. Changes nothing.
    /// </summary>
    public bool IsDeleteDue(Guid userId, DateTimeOffset now, TimeSpan delay)
    {
        if (IsLost)
        {
            return false;
        }

        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { DeleteRequestedAt: { } requested } && requested + delay <= now;
        }
    }

    /// <summary>
    /// Whether the account has a request anchored through this server that a phone kept as its last canceller can still
    /// cancel: an open reset request or a confirmed deletion request. A held-back unpairing is valid only while this holds.
    /// </summary>
    public bool HoldsCanceller(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry
                && ((entry.ResetRequestedAt is not null && entry.ResetCarryingOut is null)
                    || (entry.DeleteRequestedAt is not null && entry.DeleteCarryingOut is null));
        }
    }

    /// <summary>The accounts whose deletion is due now (none while the anchor is lost). Changes nothing.</summary>
    public IReadOnlyList<Guid> DueDeletions(DateTimeOffset now, TimeSpan delay)
    {
        if (IsLost)
        {
            return [];
        }

        lock (gate)
        {
            return [.. Load().Where(e => e.Value.DeleteRequestedAt is { } requested && requested + delay <= now).Select(e => e.Key)];
        }
    }

    /// <summary>
    /// Whether an attempt to carry out the account's deletion took its grants (phones, write credentials) away before
    /// failing; clears the mark. The cancel path asks, to tell the owner what to set up again.
    /// </summary>
    public bool TakeGrantsWithdrawn(Guid userId)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is not { GrantsWithdrawnAt: not null } current)
            {
                return false;
            }

            var entry = Copy(current);
            entry.GrantsWithdrawnAt = null;
            Store(userId, entry);
            return true;
        }
    }

    /// <summary>Whether the anchor holds anything about a reset or a deletion for the account, an unsettled intent included.</summary>
    public bool HasCancellableState(Guid userId) => HasResetState(userId) || HasDeleteRequest(userId);

    /// <summary>The accounts with a deletion request intent that has not been confirmed or dropped.</summary>
    public IReadOnlyList<Guid> WithDeleteIntents()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.DeleteRequestIntent is not null || e.Value.DeleteCarryingOut is not null).Select(e => e.Key)];
        }
    }

    /// <summary>
    /// Settles a deletion request intent at least <see cref="IntentSettle"/> old against the database: it is confirmed only
    /// if the stored due time is exactly the one that request set (<paramref name="dueAt"/> = intent +
    /// <paramref name="delay"/>), dropped otherwise (fail closed).
    /// </summary>
    public void ReconcileDeleteRequest(Guid userId, DateTimeOffset? dueAt, TimeSpan delay, DateTimeOffset now) =>
        Change(userId, entry => entry.DeleteRequestIntent + IntentSettle <= now, entry =>
        {
            var intent = entry.DeleteRequestIntent!.Value;
            var matches = dueAt is { } due && Micros(due) == Micros(intent + delay);
            (entry.DeleteRequestedAt, entry.DeleteRequestIntent) = (matches ? intent : entry.DeleteRequestedAt, null);
        });

    /// <summary>
    /// Settles the account's deletion intents against the database: a request intent as in
    /// <see cref="ReconcileDeleteRequest"/>; a deletion being carried out is finished (<see cref="FinishDelete"/>) only if
    /// the account row is gone, otherwise only the mark is dropped and the request stays as it was (fail closed). True when
    /// this finished a deletion.
    /// </summary>
    public bool ReconcileDelete(Guid userId, bool rowExists, DateTimeOffset? dueAt, TimeSpan delay, DateTimeOffset now)
    {
        ReconcileDeleteRequest(userId, dueAt, delay, now);
        if (!rowExists)
        {
            return FinishDelete(userId, now);
        }

        Change(userId, entry => entry.DeleteCarryingOut is not null, entry => entry.DeleteCarryingOut = null);
        return false;
    }

    /// <summary>
    /// Records that the due deletion is being carried out, and that its grants are about to be withdrawn. Call inside its
    /// transaction, before the commit and before withdrawing anything.
    /// </summary>
    public void BeginDelete(Guid userId, DateTimeOffset now) =>
        Change(userId, entry => entry.DeleteRequestedAt is not null, entry => (entry.DeleteCarryingOut, entry.GrantsWithdrawnAt) = (entry.DeleteRequestedAt, now));

    /// <summary>
    /// After the deletion's transaction committed: the account's entry (manifests, identity key, reset and deletion
    /// requests) is removed, and a tombstone holding only the deletion time is kept under <see cref="TombstoneKey"/>, so
    /// the anchor no longer names the account but never vouches for it again. Repeat-safe; does nothing unless a
    /// deletion is being carried out; true when this call finished it.
    /// </summary>
    public bool FinishDelete(Guid userId, DateTimeOffset now)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(userId) is not { DeleteCarryingOut: not null })
            {
                return false;
            }

            var next = new Dictionary<Guid, AnchorEntry>(Load()) { [TombstoneKey(userId)] = new AnchorEntry { DeletedAt = now } };
            next.Remove(userId);
            DurableJsonFile.Write(options.Value.AnchorFile, next);
            entries = next;
            return true;
        }
    }

    /// <summary>Whether the account was deleted through this server (its tombstone exists).</summary>
    public bool IsDeleted(Guid userId)
    {
        lock (gate)
        {
            return Tombstoned(userId);
        }
    }

    /// <summary>
    /// The key a deleted account's tombstone is kept under: the first 16 bytes of
    /// <c>SHA-256(canon("VS1","deleted-account",user_id))</c>, so the file does not list deleted accounts' ids, while
    /// someone who holds an id (from an older backup) is still recognised as deleted.
    /// </summary>
    public static Guid TombstoneKey(Guid userId)
    {
        var writer = new CanonicalWriter();
        writer.Add(Vs1Suite.Name).Add("deleted-account").Add(userId);
        return new Guid(SHA256.HashData(writer.ToArray()).AsSpan(0, 16));
    }

    // Under the lock.
    private bool Tombstoned(Guid userId) => Load().ContainsKey(TombstoneKey(userId));

    // Like Change, but an account without an entry gets an empty one first.
    private void ChangeOrAdd(Guid userId, Func<AnchorEntry, bool> applies, Action<AnchorEntry> change)
    {
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId) ?? new AnchorEntry();
            if (Tombstoned(userId) || !applies(current))
            {
                return;
            }

            var entry = Copy(current);
            change(entry);
            Store(userId, entry);
        }
    }
}
