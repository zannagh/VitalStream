// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// Every <see cref="Interval"/>: drops the ciphertext of samples deleted longer than <see cref="DeviceDeletes.UndoWindow"/>
/// ago, and the tombstones themselves after <see cref="TombstoneLifetime"/>. One account per transaction, each statement
/// bound to that account (the change feed locks per account). Dropping the ciphertext does not move the change feed.
/// Daily upload counters older than yesterday go too, and batch results older than <see cref="BatchUploads.ResultRetention"/>.
/// </summary>
public sealed partial class DeletedSamplePurge(IServiceScopeFactory scopes, TimeProvider time, ILogger<DeletedSamplePurge> logger)
    : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Uploads.DeletedSamplePurge";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static readonly TimeSpan TombstoneLifetime = TimeSpan.FromDays(30);

    public async Task PurgeOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        var now = time.GetUtcNow();
        var payloadsBefore = now - DeviceDeletes.UndoWindow;
        var tombstonesBefore = now - TombstoneLifetime;
        List<Guid> users;
        await using (var context = contexts.For(null))
        {
            // Counters of days before yesterday are read by nothing; one bulk delete across accounts, no account locks.
            var keepFrom = UploadBudget.Today(now).AddDays(-1);
            await context.UploadDays.IgnoreQueryFilters().Where(d => d.Day < keepFrom).ExecuteDeleteAsync(cancellationToken);
            var batchesBefore = now - BatchUploads.ResultRetention;
            await context.UploadBatches.IgnoreQueryFilters().Where(b => b.CreatedAt < batchesBefore).ExecuteDeleteAsync(cancellationToken);

            users = await context.Samples.IgnoreQueryFilters()
                .Where(s => s.DeletedAt <= payloadsBefore && (s.Ciphertext != null || s.DeletedAt <= tombstonesBefore))
                .Select(s => s.UserId).Distinct().ToListAsync(cancellationToken);
        }

        foreach (var userId in users)
        {
            await using var context = contexts.For(userId);
            await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var attempt = contexts.For(userId);
                await using var transaction = await attempt.Database.BeginTransactionAsync(cancellationToken);

                // First, like uploads: the stored-totals trigger updates the account row, so the order must be the same.
                await AccountLock.TakeAsync(attempt, userId, cancellationToken);
                await attempt.Samples.Where(s => s.DeletedAt <= payloadsBefore && s.Ciphertext != null).ExecuteUpdateAsync(
                    u => u.SetProperty(s => s.Ciphertext, (byte[]?)null).SetProperty(s => s.Nonce, (byte[]?)null),
                    cancellationToken);
                await attempt.Samples.Where(s => s.DeletedAt <= tombstonesBefore).ExecuteDeleteAsync(cancellationToken);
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
                await PurgeOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Purging deleted samples failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
