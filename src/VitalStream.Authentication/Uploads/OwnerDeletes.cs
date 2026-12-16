// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The owner's answer to a device's deletes, from the web UI: confirm its deletes waiting over the cap.
/// One transaction under the account lock that returns how many samples it changed; a repeat changes nothing more.
/// </summary>
public sealed class OwnerDeletes(BoundContextFactory contexts, TimeProvider time)
{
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
