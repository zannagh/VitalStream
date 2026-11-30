// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// Every <see cref="Interval"/>: marks writes no phone applied within their lifetime as expired, and tells the owner
/// about writes a phone reported as applied more than <see cref="VerifyWithin"/> ago whose sample never came back in an
/// upload (one notice per credential and sweep; each write is reported once), and deletes finished writes queued more
/// than <see cref="KeepFor"/> ago. One account per transaction.
/// </summary>
public sealed partial class WriteQueueSweeper(IServiceScopeFactory scopes, TimeProvider time, ILogger<WriteQueueSweeper> logger)
    : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Writes.WriteQueueSweeper";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static readonly TimeSpan VerifyWithin = TimeSpan.FromHours(24);

    /// <summary>
    /// How long finished writes (applied, rejected, expired) are kept, counted from when they were queued: as long as a
    /// deleted sample's tombstone, and far longer than the daily budget's day. Idempotency keys can be used again after it.
    /// </summary>
    public static readonly TimeSpan KeepFor = DeletedSamplePurge.TombstoneLifetime;

    public async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        var now = time.GetUtcNow();
        var unverifiedBefore = now - VerifyWithin;
        var purgeBefore = now - KeepFor;
        List<Guid> users;
        await using (var context = contexts.For(null))
        {
            users = await context.WriteQueue.IgnoreQueryFilters()
                .Where(w => ((w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased) && w.ExpiresAt <= now)
                            || (w.Status == WriteStatus.Applied && w.VerifiedAt == null && w.UnverifiedNoticeAt == null && w.AppliedAt <= unverifiedBefore)
                            || (w.CreatedAt <= purgeBefore && w.Status != WriteStatus.Pending && w.Status != WriteStatus.Leased))
                .Select(w => w.UserId).Distinct().ToListAsync(cancellationToken);
        }

        foreach (var userId in users)
        {
            await using var context = contexts.For(userId);
            await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var attempt = contexts.For(userId);
                await using var transaction = await attempt.Database.BeginTransactionAsync(cancellationToken);
                await AccountLock.TakeAsync(attempt, userId, cancellationToken);
                await attempt.WriteQueue
                    .Where(w => (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased) && w.ExpiresAt <= now)
                    .ExecuteUpdateAsync(u => u.SetProperty(w => w.Status, WriteStatus.Expired), cancellationToken);
                var unverified = attempt.WriteQueue
                    .Where(w => w.Status == WriteStatus.Applied && w.VerifiedAt == null && w.UnverifiedNoticeAt == null && w.AppliedAt <= unverifiedBefore);
                var credentials = await unverified.Select(w => w.CredentialId).Distinct().ToListAsync(cancellationToken);
                attempt.Notices.AddRange(credentials.Select(c => NoticeRows.New(userId, NoticeKind.WriteUnverified, now, credentialId: c)));
                await attempt.SaveChangesAsync(cancellationToken);
                await unverified.ExecuteUpdateAsync(u => u.SetProperty(w => w.UnverifiedNoticeAt, now), cancellationToken);

                // Finished rows hold plaintext type, times, ids and outcomes; they go with the deleted samples' tombstones.
                await attempt.WriteQueue
                    .Where(w => w.CreatedAt <= purgeBefore && w.Status != WriteStatus.Pending && w.Status != WriteStatus.Leased
                                && !(w.Status == WriteStatus.Applied && w.VerifiedAt == null && w.UnverifiedNoticeAt == null))
                    .ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, time, stoppingToken);
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Sweeping the write queue failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
