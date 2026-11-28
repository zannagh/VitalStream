// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Deletes a phone asks for (HealthKit deleted the samples there). A device may tombstone only samples it uploaded
/// itself, and per day at most <see cref="DailyCap"/> or <see cref="ShareCapPercent"/> % of its uploads, whichever is
/// smaller. The rest wait in <c>pending_deletes</c> for the owner, with a notice, so a stolen phone cannot wipe the
/// account. A tombstone keeps the ciphertext for <see cref="UndoWindow"/>; until then the owner can restore it.
/// </summary>
public sealed class DeviceDeletes(BoundContextFactory contexts, TimeProvider time)
{
    public const int MaxPerRequest = 500;

    public const int DailyCap = 500;

    public const int ShareCapPercent = 2;

    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(7);

    /// <summary>Tombstones or queues <paramref name="uuids"/>; null when the device may not upload (or delete) now.</summary>
    public async Task<DeleteResult?> RequestAsync(Guid userId, Guid deviceId, IReadOnlyList<Guid> uuids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uuids);
        var asked = uuids.Distinct().ToList();
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (!await context.Devices.AnyAsync(d => d.Id == deviceId && d.RevokedAt == null && !d.NeedsReconfirm, cancellationToken))
            {
                return null;
            }

            var mine = context.Samples.Where(s => s.UploadedByDevice == deviceId);
            var queued = context.PendingDeletes.Where(p => p.DeviceId == deviceId).Select(p => p.SampleUuid);
            var fresh = await mine.Where(s => asked.Contains(s.Uuid) && s.DeletedAt == null && !queued.Contains(s.Uuid))
                .Select(s => s.Uuid).ToListAsync(cancellationToken);
            var allowed = await AllowanceAsync(mine, cancellationToken);
            var now = time.GetUtcNow();
            var deleting = fresh.Take(allowed).ToList();
            var waiting = fresh.Skip(allowed).ToList();
            await mine.Where(s => deleting.Contains(s.Uuid)).ExecuteUpdateAsync(
                u => u.SetProperty(s => s.DeletedAt, now).SetProperty(s => s.DeleteRequestedAt, now),
                cancellationToken);
            if (waiting.Count > 0)
            {
                var hadPending = await queued.AnyAsync(cancellationToken);
                context.PendingDeletes.AddRange(waiting.Select(uuid => new PendingDelete
                {
                    DeviceId = deviceId, SampleUuid = uuid, UserId = userId, RequestedAt = now,
                }));
                if (!hadPending)
                {
                    context.Notices.Add(NoticeRows.New(userId, NoticeKind.DeletesPending, now));
                }

                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new DeleteResult(deleting.Count, waiting.Count, asked.Count - fresh.Count);
        });
    }

    // Deletes left today: the smaller cap minus the device's own deletes of the last 24 hours.
    private async Task<int> AllowanceAsync(IQueryable<Sample> mine, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - TimeSpan.FromDays(1);
        var uploads = await mine.CountAsync(cancellationToken);
        var today = await mine.CountAsync(s => s.DeleteRequestedAt >= since, cancellationToken);
        var cap = Math.Min(DailyCap, uploads * ShareCapPercent / 100);
        return Math.Max(0, cap - today);
    }
}
