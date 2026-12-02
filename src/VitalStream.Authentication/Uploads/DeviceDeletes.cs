// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Deletes a phone asks for (HealthKit deleted the samples there). A device may tombstone only samples it uploaded
/// itself, and per day at most <see cref="ShareCapPercent"/> % of its uploads, but no fewer than
/// <see cref="MinDailyCap"/> and no more than <see cref="DailyCap"/>. Above <see cref="DigestThreshold"/> a day the owner
/// gets one notice for that day. The rest wait in <c>pending_deletes</c> for the owner, with a notice, so a stolen phone cannot wipe the
/// account. A tombstone keeps the ciphertext for <see cref="UndoWindow"/>; until then the owner can restore it.
/// </summary>
public sealed class DeviceDeletes(BoundContextFactory contexts, TimeProvider time)
{
    public const int MaxPerRequest = 500;

    public const int DailyCap = 500;

    public const int ShareCapPercent = 2;

    /// <summary>The cap is never below this, so a phone with few uploads can still delete a few of them.</summary>
    public const int MinDailyCap = 20;

    /// <summary>A device's deletes in 24 hours above which the owner gets one notice that day, even within the cap.</summary>
    public const int DigestThreshold = 50;

    public static readonly TimeSpan UndoWindow = TimeSpan.FromDays(7);

    /// <summary>Tombstones or queues <paramref name="uuids"/>; null when the device may not upload (or delete) now.</summary>
    public Task<DeleteResult?> RequestAsync(Guid userId, Guid deviceId, IReadOnlyList<Guid> uuids, CancellationToken cancellationToken) =>
        RequestAsync(userId, deviceId, uuids, cancellationToken, cancellationToken);

    /// <summary>
    /// As above; <paramref name="untilLocked"/> (the client's) cancels until the account lock is taken, waited for at most
    /// <see cref="BatchUploads.LockWait"/> (<see cref="DeleteResult.NotNow"/> after that), and <paramref name="afterLocked"/> after.
    /// </summary>
    public async Task<DeleteResult?> RequestAsync(
        Guid userId, Guid deviceId, IReadOnlyList<Guid> uuids, CancellationToken untilLocked, CancellationToken afterLocked)
    {
        ArgumentNullException.ThrowIfNull(uuids);
        var asked = uuids.Distinct().ToList();
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(untilLocked);
            try
            {
                await AccountLock.TakeWithinAsync(context, userId, BatchUploads.LockWait, untilLocked);
            }
            catch (Exception exception) when (PostgresErrors.Is(exception, PostgresErrors.LockNotAvailable))
            {
                return DeleteResult.NotNow;
            }

            var result = await DeleteLockedAsync(context, userId, deviceId, asked, afterLocked);
            await transaction.CommitAsync(afterLocked);
            return result;
        });
    }

    private async Task<DeleteResult?> DeleteLockedAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, List<Guid> asked, CancellationToken cancellationToken)
    {
        if (!await context.Devices.AnyAsync(d => d.Id == deviceId && d.RevokedAt == null && !d.NeedsReconfirm, cancellationToken))
        {
            return null;
        }

        var mine = context.Samples.Where(s => s.UploadedByDevice == deviceId);
        var queued = context.PendingDeletes.Where(p => p.DeviceId == deviceId).Select(p => p.SampleUuid);
        var fresh = await mine.Where(s => asked.Contains(s.Uuid) && s.DeletedAt == null && !queued.Contains(s.Uuid))
            .Select(s => s.Uuid).ToListAsync(cancellationToken);
        var (allowed, today) = await AllowanceAsync(mine, cancellationToken);
        var now = time.GetUtcNow();
        var deleting = fresh.Take(allowed).ToList();
        var waiting = fresh.Skip(allowed).ToList();
        var everything = deleting.Concat(await SeriesSiblings.OfAsync(mine, deleting, cancellationToken)).ToList();
        await mine.Where(s => everything.Contains(s.Uuid)).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.DeletedAt, now).SetProperty(s => s.DeleteRequestedAt, now),
            cancellationToken);
        await DigestAsync(context, userId, deviceId, today, deleting.Count, cancellationToken);
        if (deleting.Count > 0)
        {
            await WriteVerification.MatchDeletesAsync(context, deviceId, now, cancellationToken);
        }

        if (waiting.Count > 0)
        {
            var hadPending = await queued.AnyAsync(cancellationToken);
            context.PendingDeletes.AddRange(waiting.Select(uuid => new PendingDelete
            {
                DeviceId = deviceId, SampleUuid = uuid, UserId = userId, RequestedAt = now,
            }));
            if (!hadPending)
            {
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.DeletesPending, now, deviceId: deviceId));
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        return new DeleteResult(deleting.Count, waiting.Count, asked.Count - fresh.Count);
    }

    // Deletes left today, and the device's own deletes of the last 24 hours.
    private async Task<(int Allowed, int Today)> AllowanceAsync(IQueryable<Sample> mine, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - TimeSpan.FromDays(1);
        var uploads = await mine.CountAsync(cancellationToken);

        // A series counts once, however many chunks went with it.
        var recent = mine.Where(s => s.DeleteRequestedAt >= since);
        var plain = await recent.CountAsync(s => !SeriesSiblings.Types.Contains(s.Type), cancellationToken);
        var series = await recent.Where(s => SeriesSiblings.Types.Contains(s.Type))
            .Select(s => new { s.Type, s.StartUs, s.EndUs }).Distinct().CountAsync(cancellationToken);
        var today = plain + series;
        var cap = Math.Min(DailyCap, Math.Max(MinDailyCap, uploads * ShareCapPercent / 100));
        return (Math.Max(0, cap - today), today);
    }

    // One notice per device and 24 hours once its deletes pass the threshold; the account lock makes check and insert one step.
    private async Task DigestAsync(VitalStreamDbContext context, Guid userId, Guid deviceId, int before, int deleting, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - TimeSpan.FromDays(1);
        if (before + deleting <= DigestThreshold
            || await context.Notices.AnyAsync(n => n.Kind == NoticeKind.ManyDeletes && n.DeviceId == deviceId && n.CreatedAt >= since, cancellationToken))
        {
            return;
        }

        context.Notices.Add(NoticeRows.New(userId, NoticeKind.ManyDeletes, time.GetUtcNow(), deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
    }
}
