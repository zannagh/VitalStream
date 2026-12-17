// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Push;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Deleting the whole account, after a grace of <see cref="Delay"/>. The manifest anchor alone says whether and when a
/// deletion is due; the database column is for display. Until then the account works as before and a
/// session with a passkey sign-in at most 10 minutes old, or an enrolled phone, can cancel the request; every step leaves a notice, which the web pages and the
/// phones' notice feed show. The request is recorded in the manifest anchor (outside Postgres) as an intent before its
/// transaction commits and confirmed after; only a confirmed request that is <see cref="Delay"/> old is ever carried
/// out, so a due time set in the database alone deletes nothing. Cancelling clears the anchor first, whatever the
/// database says, and then completes the unpairings held back for it (<see cref="HeldUnpairings"/>), as every path that
/// ends a pending request does. A key rotation or recovery does not cancel a deletion: it is not made moot by new keys.
/// </summary>
public sealed class AccountDeletion(
    BoundContextFactory contexts,
    ManifestAnchors anchors,
    HeldUnpairings unpairings,
    PushHints hints,
    TimeProvider time)
{
    public static readonly TimeSpan Delay = TimeSpan.FromDays(7);

    /// <summary>
    /// Schedules the deletion with <paramref name="notice"/>, or returns the due time of one already recorded in the
    /// anchor. Whether one is requested is the anchor's to say: <c>users.delete_due_at</c> is written for display only,
    /// and a value there without an anchored request (or none with one) changes nothing. A new request wakes the
    /// account's phones (the usual push hint, where APNs is on), so they read the notice within the grace.
    /// </summary>
    public async Task<DateTimeOffset?> RequestAsync(Guid userId, NoticeKind notice, CancellationToken cancellationToken)
    {
        // Whole milliseconds, so the due time the database stores is exactly this request's, for reconciling its intent.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var due = now + Delay;
        var requested = false;
        var dueAt = await new AccountRowChange
        {
            UnderLock = () => anchors.HasDeleteRequest(userId),
            Update = (context, anchored) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET delete_due_at = {due}
                WHERE id = {userId} AND NOT {anchored}
                RETURNING delete_due_at AS "Value"
                """),
            Notice = notice,
            Unchanged = _ => Task.FromResult(anchors.DeleteDueAt(userId, Delay)),
            ChangedOnce = changed => requested |= changed,
            BeforeCommit = () => anchors.IntendDeleteRequest(userId, now),
            AfterCommit = () => anchors.ConfirmDeleteRequest(userId, now),
        }.RunAsync(contexts, userId, time, cancellationToken);
        if (requested)
        {
            await WakePhonesAsync(userId, cancellationToken);
        }

        return dueAt;
    }

    /// <summary>
    /// Requests the deletion of an account that was never ready and has been in an unfinished setup state for <paramref name="age"/>, as due
    /// already: the request is recorded as made <see cref="Delay"/> ago, so <see cref="DeletionWorker"/> carries it out at
    /// its next round. Decided under the row lock, so an account that became ready meanwhile is left alone. True when
    /// this call made the request.
    /// </summary>
    public async Task<bool> RequestUnfinishedAsync(Guid userId, TimeSpan age, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var requestedAt = now - Delay;
        var cutoff = time.GetUtcNow() - age;
        var requested = false;
        await new AccountRowChange
        {
            UnderLock = () => anchors.HasDeleteRequest(userId),
            Update = (context, anchored) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET delete_due_at = {now}
                WHERE id = {userId} AND NOT {anchored} AND account_state <> 'Ready' AND first_ready_at IS NULL AND account_state_since <= {cutoff}
                RETURNING delete_due_at AS "Value"
                """),
            Notice = NoticeKind.DeletionRequested,
            Unchanged = _ => Task.FromResult<DateTimeOffset?>(null),
            ChangedOnce = changed => requested |= changed,
            BeforeCommit = () => anchors.IntendDeleteRequest(userId, requestedAt),
            AfterCommit = () => anchors.ConfirmDeleteRequest(userId, requestedAt),
        }.RunAsync(contexts, userId, time, cancellationToken);
        return requested;
    }

    /// <summary>Cancels a requested deletion; true when this call (or a repeat of it) cancelled one.</summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Outside Postgres first, whatever the row says: a deletion cancelled here is never carried out. The notice is
        // written when the anchor held a request, also when the column had been cleared in the database.
        var anchored = anchors.HasDeleteRequest(userId);
        var grantsLost = anchors.TakeGrantsWithdrawn(userId);
        anchors.CancelDelete(userId);
        var cancelled = false;
        await new AccountRowChange
        {
            Update = (context, _) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET delete_due_at = NULL
                WHERE id = {userId} AND (delete_due_at IS NOT NULL OR {anchored})
                RETURNING now() AS "Value"
                """),
            Notice = NoticeKind.DeletionCancelled,
            AlsoNotice = grantsLost ? NoticeKind.DeletionGrantsWithdrawn : null,
            Unchanged = _ => Task.FromResult<DateTimeOffset?>(null),
            ChangedOnce = changed => cancelled |= changed,
        }.RunAsync(contexts, userId, time, cancellationToken);

        // Phones whose unpairing was held back only for this request are unpaired now (database first, then their grants).
        await unpairings.CompleteAsync(contexts, userId, time.GetUtcNow(), cancellationToken);
        return cancelled;
    }

    /// <summary>When the requested deletion is due, as the anchor records it; null when none is requested.</summary>
    public DateTimeOffset? Due(Guid userId) => anchors.DeleteDueAt(userId, Delay);

    // Every live phone of the account; the hint itself is throttled per phone and sent only to granted ones.
    private async Task WakePhonesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        foreach (var deviceId in await context.Devices.Where(d => d.RevokedAt == null).Select(d => d.Id).ToListAsync(cancellationToken))
        {
            hints.Notify(userId, deviceId);
        }
    }
}
