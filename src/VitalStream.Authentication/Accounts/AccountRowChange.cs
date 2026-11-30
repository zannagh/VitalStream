// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// One conditional change of the account row with its notice, as the delayed reset and the account deletion make them:
/// the row is locked first, the update decides atomically, and the notice is written in the same transaction only when
/// the row changed. A repeat after a lost commit reply finds the row already changed and writes no second notice. The
/// whole block runs inside the execution strategy with a fresh context per attempt.
/// </summary>
internal sealed class AccountRowChange
{
    /// <summary>Runs before the update, with the row locked; whatever it returns is handed to the update.</summary>
    public Func<bool> UnderLock { get; init; } = () => false;

    public required Func<VitalStreamDbContext, bool, IQueryable<DateTimeOffset>> Update { get; init; }

    public required NoticeKind Notice { get; init; }

    /// <summary>A second notice for the same change, if any.</summary>
    public NoticeKind? AlsoNotice { get; init; }

    /// <summary>What the change answers when the row did not change.</summary>
    public required Func<VitalStreamDbContext, Task<DateTimeOffset?>> Unchanged { get; init; }

    public Action<bool>? ChangedOnce { get; init; }

    public Action? BeforeCommit { get; init; }

    public Action? AfterCommit { get; init; }

    public async Task<DateTimeOffset?> RunAsync(BoundContextFactory contexts, Guid userId, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {userId} FOR UPDATE").ToListAsync(cancellationToken);
            var changed = await Update(context, UnderLock()).ToListAsync(cancellationToken);
            ChangedOnce?.Invoke(changed.Count == 1);
            if (changed.Count == 0)
            {
                return await Unchanged(context);
            }

            context.Notices.Add(NoticeRows.New(userId, Notice, time.GetUtcNow()));
            if (AlsoNotice is { } also)
            {
                context.Notices.Add(NoticeRows.New(userId, also, time.GetUtcNow()));
            }

            await context.SaveChangesAsync(cancellationToken);
            BeforeCommit?.Invoke();
            await transaction.CommitAsync(cancellationToken);
            AfterCommit?.Invoke();
            return (DateTimeOffset?)changed[0];
        });
    }
}
