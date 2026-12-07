// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// The delayed reset for an account whose passphrase and recovery code are both lost. It needs no passphrase (that is
/// its point), only a fresh sign-in and an explicit confirmation, and is carried out <see cref="Delay"/> later by the
/// <see cref="ResetWorker"/>. Until then an unlocked session of the account can cancel it (and, later, an enrolled
/// device), never a session that only signed in; a full rotation or recovery also cancels it. Every step leaves a
/// notice. Each change is one transaction inside the execution strategy, safe to repeat. The request time is also
/// recorded in the manifest anchor (outside Postgres): as an intent before the commit, confirmed after it. The worker
/// carries a reset out only once a confirmed request is <see cref="Delay"/> old, so a due time set in the database alone
/// resets nothing, and a request whose commit failed leaves nothing that counts.
/// </summary>
public sealed class AccountReset(BoundContextFactory contexts, ManifestAnchors anchors, HeldUnpairings unpairings, TimeProvider time)
{
    public static readonly TimeSpan Delay = TimeSpan.FromHours(72);

    /// <summary>
    /// Schedules the reset, or returns the time of one already scheduled. Null when the account has no keys to reset.
    /// The conditional update decides atomically, so two requests schedule one reset and write one notice.
    /// </summary>
    public Task<DateTimeOffset?> RequestAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Whole milliseconds, so the due time the database stores is exactly this request's, for reconciling its intent.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var due = now + Delay;
        return new AccountRowChange
        {
            Update = (context, _) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET reset_due_at = {due}
                WHERE id = {userId} AND reset_due_at IS NULL AND (identity_public_key IS NOT NULL OR phone_pin IS NOT NULL)
                RETURNING reset_due_at AS "Value"
                """),
            Notice = NoticeKind.ResetRequested,
            Unchanged = async context => await context.Users.Select(u => u.ResetDueAt).SingleAsync(cancellationToken),
            BeforeCommit = () => anchors.IntendResetRequest(userId, now),
            AfterCommit = () => anchors.ConfirmResetRequest(userId, now),
        }.RunAsync(contexts, userId, time, cancellationToken);
    }

    /// <summary>
    /// Cancels a scheduled reset; true when this call (or a repeat of it) cancelled one. A reset already carried out, or
    /// claimed by the worker first, cannot be cancelled.
    /// </summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Outside Postgres first, whatever the row says: a reset cancelled here is never carried out.
        anchors.CancelReset(userId);
        var cancelled = false;
        await new AccountRowChange
        {
            Update = (context, _) => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET reset_due_at = NULL
                WHERE id = {userId} AND reset_due_at IS NOT NULL AND (identity_public_key IS NOT NULL OR phone_pin IS NOT NULL)
                RETURNING now() AS "Value"
                """),
            Notice = NoticeKind.ResetCancelled,
            Unchanged = _ => Task.FromResult<DateTimeOffset?>(null),
            ChangedOnce = changed => cancelled |= changed,
        }.RunAsync(contexts, userId, time, cancellationToken);

        // Phones whose unpairing was held back only for this reset are unpaired now (database first, then their grants).
        await unpairings.CompleteAsync(contexts, userId, time.GetUtcNow(), cancellationToken);
        return cancelled;
    }

    public async Task<DateTimeOffset?> DueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.Select(u => u.ResetDueAt).SingleAsync(cancellationToken);
    }
}
