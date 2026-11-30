// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Deleting the whole account, after a grace of <see cref="Delay"/>. Until then the account works as before and any
/// unlocked session or enrolled phone can cancel the request; every step leaves a notice, which the web pages and the
/// phones' notice feed show. The request is recorded in the manifest anchor (outside Postgres) as an intent before its
/// transaction commits and confirmed after; only a confirmed request that is <see cref="Delay"/> old is ever carried
/// out, so a due time set in the database alone deletes nothing. Cancelling clears the anchor first, whatever the
/// database says, and then completes the unpairings held back for it (<see cref="HeldUnpairings"/>), as every path that
/// ends a pending request does. A key rotation or recovery does not cancel a deletion: it is not made moot by new keys.
/// </summary>
public sealed class AccountDeletion(BoundContextFactory contexts, ManifestAnchors anchors, HeldUnpairings unpairings, TimeProvider time)
{
    public static readonly TimeSpan Delay = TimeSpan.FromDays(7);

    /// <summary>
    /// Schedules the deletion with <paramref name="notice"/>, or returns the due time of one already requested through
    /// this server. A due time the anchor knows nothing of (set in the database alone) is replaced by a real request.
    /// </summary>
    public Task<DateTimeOffset?> RequestAsync(Guid userId, NoticeKind notice, CancellationToken cancellationToken)
    {
        // Whole milliseconds, so the due time the database stores is exactly this request's, for reconciling its intent.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var due = now + Delay;
        return new AccountRowChange
        {
            UnderLock = () => anchors.HasDeleteRequest(userId),
            Update = (context, anchored) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET delete_due_at = {due}
                WHERE id = {userId} AND (delete_due_at IS NULL OR NOT {anchored})
                RETURNING delete_due_at AS "Value"
                """),
            Notice = notice,
            Unchanged = async context => await context.Users.Select(u => u.DeleteDueAt).SingleAsync(cancellationToken),
            BeforeCommit = () => anchors.IntendDeleteRequest(userId, now),
            AfterCommit = () => anchors.ConfirmDeleteRequest(userId, now),
        }.RunAsync(contexts, userId, time, cancellationToken);
    }

    /// <summary>Cancels a requested deletion; true when this call (or a repeat of it) cancelled one.</summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Outside Postgres first, whatever the row says: a deletion cancelled here is never carried out.
        anchors.CancelDelete(userId);
        var cancelled = false;
        await new AccountRowChange
        {
            Update = (context, _) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET delete_due_at = NULL
                WHERE id = {userId} AND delete_due_at IS NOT NULL
                RETURNING now() AS "Value"
                """),
            Notice = NoticeKind.DeletionCancelled,
            Unchanged = _ => Task.FromResult<DateTimeOffset?>(null),
            ChangedOnce = changed => cancelled |= changed,
        }.RunAsync(contexts, userId, time, cancellationToken);

        // Phones whose unpairing was held back only for this request are unpaired now (database first, then their grants).
        await unpairings.CompleteAsync(contexts, userId, time.GetUtcNow(), cancellationToken);
        return cancelled;
    }

    public async Task<DateTimeOffset?> DueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.Select(u => u.DeleteDueAt).SingleAsync(cancellationToken);
    }
}
