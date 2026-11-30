// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Carries out due account deletions, every <see cref="Interval"/>, one account per transaction with every statement
/// bound to that account. Which deletions are due is the manifest anchor's to say alone: a request confirmed through
/// this server at least <see cref="AccountDeletion.Delay"/> ago (the database column is for display only). Everything of the account
/// goes: its rows in every table, the account row last; its phones' and credentials' grants outside Postgres (withdrawn
/// before the commit, so a failure leaves rights taken away, never given); its unlocked keys in this process; and
/// whatever the <see cref="IAccountDeletionHook"/>s hold outside (the Apple grant is revoked at Apple). The anchor
/// keeps only a tombstone (<see cref="ManifestAnchors.FinishDelete"/>): no manifest, key or request time, and no
/// account id in the clear; it lets nothing restored from an older database backup be vouched for again.
/// </summary>
public sealed partial class DeletionWorker(
    IServiceScopeFactory scopes,
    KeyVault vault,
    ManifestAnchors anchors,
    DeviceGrants deviceGrants,
    HeldUnpairings unpairings,
    WriteGrants writeGrants,
    IEnumerable<IAccountDeletionHook> hooks,
    TimeProvider time,
    ILogger<DeletionWorker> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.DeletionWorker";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        var now = time.GetUtcNow();
        await using (var context = contexts.For(null))
        {
            await ReconcileAsync(context, now, cancellationToken);
        }

        // Due by the anchor alone: users.delete_due_at is for display and neither starts nor stops a deletion.
        var due = anchors.DueDeletions(now, AccountDeletion.Delay);

        // One account failing (its transaction, or a call outside) never holds up the others: each is tried on its own,
        // and a failure is logged by exception type only and tried again next tick.
        foreach (var userId in due)
        {
            try
            {
                if (await DeleteAsync(contexts, userId, now, cancellationToken))
                {
                    LogDeleted();
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }

        // Work the hooks left over from earlier deletions (a revocation Apple refused, say); one failing hook stops nothing.
        foreach (var hook in hooks)
        {
            try
            {
                await hook.RetryAsync(now, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, time, stoppingToken);
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    private async Task<bool> DeleteAsync(BoundContextFactory contexts, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!anchors.IsDeleteDue(userId, now, AccountDeletion.Delay))
        {
            return false;
        }

        // Calls outside (revoking at Apple) run before the transaction, never while the account row is locked; they are
        // repeat-safe, re-check the request right before acting, and never hold the deletion up. What they could not take
        // back is reported if a cancel lands before the transaction below sees the request.
        List<NoticeKind> undone = [];
        foreach (var hook in hooks)
        {
            try
            {
                if (await hook.BeforeDeleteAsync(userId, () => anchors.IsDeleteDue(userId, now, AccountDeletion.Delay), cancellationToken) is { } notice)
                {
                    undone.Add(notice);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }

        await using var outer = contexts.For(userId);
        var deleted = await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            // The row lock serialises with a cancel and an unpairing; the anchor is read again under it. A missing row (gone
            // from the database some other way) is still finished: grants withdrawn, tombstone written.
            var row = await context.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {userId} FOR UPDATE").ToListAsync(cancellationToken);
            if (!anchors.IsDeleteDue(userId, now, AccountDeletion.Delay))
            {
                // Cancelled after a hook acted: tell the owner what is to be set up again.
                if (row.Count == 1 && undone.Count > 0)
                {
                    context.Notices.AddRange(undone.Select(kind => NoticeRows.New(userId, kind, now)));
                    await context.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                return false;
            }

            anchors.BeginDelete(userId, now);

            // Rights outside Postgres go first: phones (held-back ones included) and the credentials' write grants.
            var held = await unpairings.MarkAsync(context, userId, now, cancellationToken);
            deviceGrants.WithdrawAccount(userId);
            writeGrants.WithdrawAccount(userId);
            vault.LockUser(userId);
            await AccountRows.DeleteAllAsync(context, userId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            anchors.FinishDelete(userId, now);
            unpairings.Finish(userId, held);
            AfterDelete(userId, now);

            return true;
        });

        // Also after an attempt whose commit reply was lost: nothing of the account may stay unlocked here.
        vault.LockUser(userId);
        return deleted;
    }

    // Settles anchor intents whose transaction failed or whose finalization was lost, against what the database shows.
    private async Task ReconcileAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = anchors.WithDeleteIntents();
        if (pending.Count == 0)
        {
            return;
        }

        var rows = await context.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => pending.Contains(u.Id))
            .Select(u => new { u.Id, u.DeleteDueAt })
            .ToDictionaryAsync(u => u.Id, cancellationToken);
        foreach (var userId in pending)
        {
            var row = rows.GetValueOrDefault(userId);

            // A deletion whose commit reply was lost is finished here: the hooks' after-step runs for it too.
            if (anchors.ReconcileDelete(userId, row is not null, row?.DeleteDueAt, AccountDeletion.Delay, now))
            {
                AfterDelete(userId, now);
            }
        }
    }

    private void AfterDelete(Guid userId, DateTimeOffset now)
    {
        foreach (var hook in hooks)
        {
            hook.AfterDelete(userId, now);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Carrying out due account deletions failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "An account was deleted")]
    private partial void LogDeleted();
}
