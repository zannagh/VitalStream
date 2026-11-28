// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// The delayed reset for an account whose passphrase and recovery code are both lost. It needs no passphrase (that is
/// its point), only a fresh sign-in and an explicit confirmation, and is carried out <see cref="Delay"/> later by the
/// <see cref="ResetWorker"/>. Until then any live session of the account can cancel it (and, later, any paired device),
/// and every step leaves a notice. Each change is one transaction inside the execution strategy, safe to repeat.
/// </summary>
public sealed class AccountReset(BoundContextFactory contexts, TimeProvider time)
{
    public static readonly TimeSpan Delay = TimeSpan.FromHours(72);

    /// <summary>
    /// Schedules the reset, or returns the time of one already scheduled. Null when the account has no keys to reset.
    /// </summary>
    public Task<DateTimeOffset?> RequestAsync(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync(userId, user =>
        {
            if (user.IdentityPublicKey is null || user.ResetDueAt is not null)
            {
                return (user.ResetDueAt, null);
            }

            user.ResetDueAt = time.GetUtcNow() + Delay;
            return (user.ResetDueAt, NoticeKind.ResetRequested);
        }, cancellationToken);

    /// <summary>Cancels a scheduled reset; true when one was cancelled (by this call or a repeat of it).</summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        var cancelled = false;
        await ChangeAsync(userId, user =>
        {
            cancelled = user.ResetDueAt is not null || cancelled;
            if (user.ResetDueAt is null)
            {
                return (null, null);
            }

            user.ResetDueAt = null;
            return (null, NoticeKind.ResetCancelled);
        }, cancellationToken);
        return cancelled;
    }

    public async Task<DateTimeOffset?> DueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.Select(u => u.ResetDueAt).SingleAsync(cancellationToken);
    }

    private async Task<DateTimeOffset?> ChangeAsync(
        Guid userId,
        Func<User, (DateTimeOffset? Result, NoticeKind? Notice)> change,
        CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var user = await context.Users.SingleAsync(cancellationToken);
            var (result, notice) = change(user);
            if (notice is { } kind)
            {
                context.Notices.Add(NoticeRows.New(userId, kind, time.GetUtcNow()));
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }
}
