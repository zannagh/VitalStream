// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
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
public sealed class AccountReset(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants deviceGrants, TimeProvider time)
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
        return ChangeAsync(
            userId,
            context => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET reset_due_at = {due}
                WHERE id = {userId} AND reset_due_at IS NULL AND identity_public_key IS NOT NULL
                RETURNING reset_due_at AS "Value"
                """),
            NoticeKind.ResetRequested,
            async context => await context.Users.Select(u => u.ResetDueAt).SingleAsync(cancellationToken),
            cancellationToken,
            beforeCommit: () => anchors.IntendResetRequest(userId, now),
            afterCommit: () => anchors.ConfirmResetRequest(userId, now));
    }

    /// <summary>
    /// Cancels a scheduled reset; true when this call (or a repeat of it) cancelled one. A reset already carried out, or
    /// claimed by the worker first, cannot be cancelled.
    /// </summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Outside Postgres first, whatever the row says: a reset cancelled here is never carried out, and phones whose
        // unpairing was held back only for it lose their grant now.
        anchors.CancelReset(userId);
        var held = deviceGrants.WithdrawUnpairPending(userId);
        var cancelled = false;
        await ChangeAsync(
            userId,
            context => context.Database.SqlQuery<DateTimeOffset>(
                $"""
                UPDATE users SET reset_due_at = NULL
                WHERE id = {userId} AND reset_due_at IS NOT NULL AND identity_public_key IS NOT NULL
                RETURNING now() AS "Value"
                """),
            NoticeKind.ResetCancelled,
            _ => Task.FromResult<DateTimeOffset?>(null),
            cancellationToken,
            changed => cancelled |= changed);
        await CompleteUnpairingsAsync(userId, held, cancellationToken);
        return cancelled;
    }

    public async Task<DateTimeOffset?> DueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.Select(u => u.ResetDueAt).SingleAsync(cancellationToken);
    }

    /// <summary>
    /// Completes unpairings that were held back only for the reset that just ended: the phones are marked unpaired, with
    /// a notice each. Repeat-safe.
    /// </summary>
    internal static async Task CompleteUnpairingsAsync(VitalStreamDbContext context, IReadOnlyList<Guid> held, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (held.Count == 0)
        {
            return;
        }

        var open = await context.Devices.Where(d => held.Contains(d.Id) && d.RevokedAt == null).Select(d => new { d.Id, d.UserId }).ToListAsync(cancellationToken);
        await context.Devices.Where(d => held.Contains(d.Id) && d.RevokedAt == null).ExecuteUpdateAsync(
            u => u.SetProperty(d => d.RevokedAt, now).SetProperty(d => d.PendingTokenHash, (byte[]?)null),
            cancellationToken);
        context.Notices.AddRange(open.Select(d => NoticeRows.New(d.UserId, NoticeKind.DeviceUnpaired, now, deviceId: d.Id)));
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task CompleteUnpairingsAsync(Guid userId, IReadOnlyList<Guid> held, CancellationToken cancellationToken)
    {
        if (held.Count == 0)
        {
            return;
        }

        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await CompleteUnpairingsAsync(context, held, time.GetUtcNow(), cancellationToken);
        });
    }

    // One attempt: the conditional update, and the notice in the same transaction when it changed the row; otherwise the
    // current state. A repeat after a lost commit reply finds the row already changed and writes no second notice.
    private async Task<DateTimeOffset?> ChangeAsync(
        Guid userId,
        Func<VitalStreamDbContext, IQueryable<DateTimeOffset>> update,
        NoticeKind notice,
        Func<VitalStreamDbContext, Task<DateTimeOffset?>> unchanged,
        CancellationToken cancellationToken,
        Action<bool>? changedOnce = null,
        Action? beforeCommit = null,
        Action? afterCommit = null)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var changed = await update(context).ToListAsync(cancellationToken);
            changedOnce?.Invoke(changed.Count == 1);
            if (changed.Count == 0)
            {
                return await unchanged(context);
            }

            context.Notices.Add(NoticeRows.New(userId, notice, time.GetUtcNow()));
            await context.SaveChangesAsync(cancellationToken);
            beforeCommit?.Invoke();
            await transaction.CommitAsync(cancellationToken);
            afterCommit?.Invoke();
            return (DateTimeOffset?)changed[0];
        });
    }
}
