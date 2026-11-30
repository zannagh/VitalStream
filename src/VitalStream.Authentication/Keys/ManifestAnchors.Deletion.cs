// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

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

    /// <summary>Whether a deletion request, confirmed or still an intent, is recorded for the account.</summary>
    public bool HasDeleteRequest(Guid userId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId) is { } entry && (entry.DeleteRequestedAt is not null || entry.DeleteRequestIntent is not null);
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
                && ((entry.ResetRequestedAt is not null && entry.ResetCarryingOut is null) || entry.DeleteRequestedAt is not null);
        }
    }

    /// <summary>Whether the anchor holds anything about a reset or a deletion for the account, an unsettled intent included.</summary>
    public bool HasCancellableState(Guid userId) => HasResetState(userId) || HasDeleteRequest(userId);

    /// <summary>The accounts with a deletion request intent that has not been confirmed or dropped.</summary>
    public IReadOnlyList<Guid> WithDeleteIntents()
    {
        lock (gate)
        {
            return [.. Load().Where(e => e.Value.DeleteRequestIntent is not null).Select(e => e.Key)];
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

    // Like Change, but an account without an entry gets an empty one first.
    private void ChangeOrAdd(Guid userId, Func<AnchorEntry, bool> applies, Action<AnchorEntry> change)
    {
        lock (gate)
        {
            var current = Load().GetValueOrDefault(userId) ?? new AnchorEntry();
            if (!applies(current))
            {
                return;
            }

            var entry = Copy(current);
            change(entry);
            Store(userId, entry);
        }
    }
}
