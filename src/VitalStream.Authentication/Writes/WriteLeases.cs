// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The phone's side of the queue. A phone fetches only writes addressed to it that have not expired, shared out round
/// robin between the consumers that wrote them and skipping those of muted or revoked keys, each leased for <see cref="LeaseTime"/> (a fetch
/// after that hands it out again). It reports each one applied or rejected, once; the
/// same report again is a no-op, a different one is refused. Expired writes are marked so on fetch. Everything runs
/// under the account lock, like uploads, so a report and the upload that verifies it cannot race.
/// </summary>
public sealed class WriteLeases(BoundContextFactory contexts, DeviceGrants devices, TimeProvider time)
{
    public const int MaxPerFetch = 20;

    /// <summary>Waiting writes looked at per fetch to share it out; above the per-credential caps times a few consumers.</summary>
    public const int MaxConsidered = 1000;

    public static readonly TimeSpan LeaseTime = TimeSpan.FromMinutes(5);

    /// <summary>Leases the phone's next writes; null when the phone may not get writes (see <see cref="SealableDevices"/>).</summary>
    public async Task<IReadOnlyList<QueuedWrite>?> LeaseAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync<IReadOnlyList<QueuedWrite>?>(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var now = time.GetUtcNow();
            if (!await IsSealableAsync(context, deviceId, now, cancellationToken))
            {
                return null;
            }

            await context.WriteQueue
                .Where(w => w.DeviceId == deviceId && (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased) && w.ExpiresAt <= now)
                .ExecuteUpdateAsync(u => u.SetProperty(w => w.Status, WriteStatus.Expired), cancellationToken);

            // A muted key's writes wait no more, and a revoked one's (a leaked key's too) are never handed to the phone.
            var silenced = context.ApiCredentials.Where(c => c.MutedAt != null || c.RevokedAt != null).Select(c => c.Id);
            var waiting = await context.WriteQueue
                .Where(w => w.DeviceId == deviceId && w.ExpiresAt > now && !silenced.Contains(w.CredentialId)
                            && (w.Status == WriteStatus.Pending || (w.Status == WriteStatus.Leased && w.LeaseExpiresAt <= now)))
                .OrderBy(w => w.CreatedAt)
                .Take(MaxConsidered)
                .ToListAsync(cancellationToken);
            var due = RoundRobin(waiting);
            foreach (var write in due)
            {
                (write.Status, write.LeaseExpiresAt) = (WriteStatus.Leased, now + LeaseTime);
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return due;
        });
    }

    /// <summary>Records the phone's report on one of its writes.</summary>
    public async Task<AckOutcome> AckAsync(Guid userId, Guid deviceId, Guid writeId, WriteAck ack, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ack);
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (!await IsSealableAsync(context, deviceId, time.GetUtcNow(), cancellationToken))
            {
                return AckOutcome.Forbidden;
            }

            var write = await context.WriteQueue.SingleOrDefaultAsync(w => w.Id == writeId && w.DeviceId == deviceId, cancellationToken);
            if (write is null)
            {
                return AckOutcome.NotFound;
            }

            var outcome = Record(write, ack, time.GetUtcNow());
            if (outcome == AckOutcome.Recorded)
            {
                await context.SaveChangesAsync(cancellationToken);
                await VerifyAsync(context, write, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return outcome;
        });
    }

    // The oldest write of each credential first (credentials by their oldest write), then each one's second, and so on:
    // one consumer's backlog cannot crowd out the others, and a phone asks about one consumer at a time only if it must.
    private static List<QueuedWrite> RoundRobin(List<QueuedWrite> waiting) =>
        [.. waiting
            .GroupBy(w => w.CredentialId)
            .SelectMany((group, order) => group.Select((write, rank) => (write, rank, order)))
            .OrderBy(x => x.rank)
            .ThenBy(x => x.order)
            .Take(MaxPerFetch)
            .Select(x => x.write)];

    // Active in the database and recorded with its stored key in the device grant file (outside it): a device row someone
    // inserted, revived or re-keyed there can neither fetch nor report writes.
    private async Task<bool> IsSealableAsync(VitalStreamDbContext context, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var device = await context.Devices.AsNoTracking().Active(now).SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken);
        return device is not null && devices.Allows(device);
    }

    // Applies the report to the tracked row; Recorded also when the same report was there already.
    private static AckOutcome Record(QueuedWrite write, WriteAck ack, DateTimeOffset now)
    {
        if (IsMalformed(write, ack))
        {
            return AckOutcome.Invalid;
        }

        if (write.Status is WriteStatus.Applied or WriteStatus.Rejected)
        {
            return IsSameReport(write, ack) ? AckOutcome.Recorded : AckOutcome.Conflict;
        }

        if (write.Status != WriteStatus.Leased || write.ExpiresAt <= now)
        {
            return AckOutcome.Conflict;
        }

        write.Status = ack.Applied ? WriteStatus.Applied : WriteStatus.Rejected;
        write.AppliedAt = ack.Applied ? now : null;
        write.AppliedSampleUuid = ack.SampleUuid;
        write.Rejection = ack.Rejection;
        write.LeaseExpiresAt = null;
        return AckOutcome.Recorded;
    }

    // Applied takes a sample id for a create and none for a delete; rejected takes a reason and no sample id.
    private static bool IsMalformed(QueuedWrite write, WriteAck ack)
    {
        var isCreate = write.Operation == WriteOperation.Create;
        return ack.Applied ? isCreate != ack.SampleUuid.HasValue || ack.Rejection is not null : ack.Rejection is null || ack.SampleUuid is not null;
    }

    private static bool IsSameReport(QueuedWrite write, WriteAck ack) =>
        ack.Applied
            ? write.Status == WriteStatus.Applied && write.AppliedSampleUuid == ack.SampleUuid
            : write.Status == WriteStatus.Rejected && write.Rejection == ack.Rejection;

    // The sample may already have come back (the phone uploaded before it reported).
    private Task VerifyAsync(VitalStreamDbContext context, QueuedWrite write, CancellationToken cancellationToken) =>
        write.Status != WriteStatus.Applied ? Task.CompletedTask
        : write.Operation == WriteOperation.Create ? WriteVerification.MatchCreatesAsync(context, write.DeviceId, time.GetUtcNow(), cancellationToken)
        : WriteVerification.MatchDeletesAsync(context, write.DeviceId, time.GetUtcNow(), cancellationToken);
}
