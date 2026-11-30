// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Completes unpairings that were held back only because the phone was the last canceller of a pending reset. Every
/// path that ends or clears a reset calls it: cancelling, carrying it out, and a key rotation or recovery. The database
/// part comes first (<see cref="MarkAsync"/>, inside the caller's transaction: the phone is marked unpaired, with a
/// notice); the grants are withdrawn only after that commit (<see cref="Finish"/>). A failed or repeated attempt
/// therefore finds the grants still held back and simply does it again, and a phone already marked gets no second
/// notice. Should the process stop between commit and withdrawal, the unpaired row signs in nowhere and the device
/// grant sweep drops its grant.
/// </summary>
public sealed class HeldUnpairings(DeviceGrants grants)
{
    /// <summary>Marks the account's held-back phones unpaired. Returns them, for <see cref="Finish"/> after the commit.</summary>
    public async Task<IReadOnlyList<Guid>> MarkAsync(VitalStreamDbContext context, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var held = grants.UnpairPendingOf(userId);
        if (held.Count == 0)
        {
            return held;
        }

        var open = await context.Devices.Where(d => held.Contains(d.Id) && d.RevokedAt == null).Select(d => d.Id).ToListAsync(cancellationToken);
        if (open.Count > 0)
        {
            await context.Devices.Where(d => open.Contains(d.Id) && d.RevokedAt == null).ExecuteUpdateAsync(
                u => u.SetProperty(d => d.RevokedAt, now).SetProperty(d => d.PendingTokenHash, (byte[]?)null),
                cancellationToken);
            context.Notices.AddRange(open.Select(id => NoticeRows.New(userId, NoticeKind.DeviceUnpaired, now, deviceId: id)));
            await context.SaveChangesAsync(cancellationToken);
        }

        return held;
    }

    /// <summary>Withdraws the grants of <paramref name="held"/> (those still held back). Call after the commit.</summary>
    public void Finish(Guid userId, IReadOnlyList<Guid> held) => grants.WithdrawUnpairPending(userId, held);

    /// <summary>Both steps in a transaction of its own, repeated on transient errors.</summary>
    public async Task CompleteAsync(BoundContextFactory contexts, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        if (grants.UnpairPendingOf(userId).Count == 0)
        {
            return;
        }

        await using var outer = contexts.For(userId);
        var held = await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var marked = await MarkAsync(context, userId, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return marked;
        });
        Finish(userId, held);
    }
}
