// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The owner's answers to a device's deletes, from the web UI: restore what the device tombstoned since a time (within
/// the undo window), discard everything it uploaded since a time, and confirm or drop its deletes waiting over the cap.
/// Each is one transaction under the account lock and returns how many samples it changed; a repeat changes nothing more.
/// </summary>
public sealed class OwnerDeletes(BoundContextFactory contexts, TimeProvider time)
{
    public Task<int> RestoreAsync(Guid userId, Guid deviceId, DateTimeOffset since, CancellationToken cancellationToken) =>
        RunAsync(userId, async context =>
        {
            var undoable = Math.Max(since.UtcTicks, (time.GetUtcNow() - DeviceDeletes.UndoWindow).UtcTicks);
            var from = new DateTimeOffset(undoable, TimeSpan.Zero);
            await context.PendingDeletes.Where(p => p.DeviceId == deviceId).ExecuteDeleteAsync(cancellationToken);
            return await context.Samples
                .Where(s => s.UploadedByDevice == deviceId && s.DeleteRequestedAt != null && s.DeletedAt >= from && s.Ciphertext != null)
                .ExecuteUpdateAsync(
                    u => u.SetProperty(s => s.DeletedAt, (DateTimeOffset?)null).SetProperty(s => s.DeleteRequestedAt, (DateTimeOffset?)null),
                    cancellationToken);
        });

    public Task<int> DiscardAsync(Guid userId, Guid deviceId, DateTimeOffset since, CancellationToken cancellationToken) =>
        RunAsync(userId, context =>
        {
            var now = time.GetUtcNow();
            return context.Samples
                .Where(s => s.UploadedByDevice == deviceId && s.UploadedAt >= since && s.DeletedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, now), cancellationToken);
        });

    public Task<int> ConfirmPendingAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        RunAsync(userId, async context =>
        {
            var now = time.GetUtcNow();
            var pending = await context.PendingDeletes.Where(p => p.DeviceId == deviceId).Select(p => p.SampleUuid).ToListAsync(cancellationToken);
            var mine = context.Samples.Where(s => s.UploadedByDevice == deviceId);
            var everything = pending.Concat(await SeriesSiblings.OfAsync(mine, pending, cancellationToken)).ToList();
            var deleted = await mine
                .Where(s => everything.Contains(s.Uuid) && s.DeletedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.DeletedAt, now), cancellationToken);
            await context.PendingDeletes.Where(p => p.DeviceId == deviceId).ExecuteDeleteAsync(cancellationToken);
            return deleted;
        });

    public Task<int> DropPendingAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken) =>
        RunAsync(userId, context => context.PendingDeletes.Where(p => p.DeviceId == deviceId).ExecuteDeleteAsync(cancellationToken));

    public async Task<int> PendingCountAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.PendingDeletes.CountAsync(p => p.DeviceId == deviceId, cancellationToken);
    }

    private async Task<int> RunAsync(Guid userId, Func<VitalStreamDbContext, Task<int>> change)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync();
            await AccountLock.TakeAsync(context, userId, CancellationToken.None);
            var changed = await change(context);
            await transaction.CommitAsync();
            return changed;
        });
    }
}
