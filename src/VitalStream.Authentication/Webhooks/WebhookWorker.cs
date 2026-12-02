// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Looks every few seconds for webhooks that may have something to send and gives each one attempt, a few accounts at a
/// time, so a slow target never holds up more than its own account. Once an hour it also drops old log rows and tells
/// owners of idle hooks.
/// </summary>
public sealed partial class WebhookWorker(IServiceScopeFactory scopes, IOptions<WebhookOptions> options, TimeProvider time, ILogger<WebhookWorker> logger)
    : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Webhooks.WebhookWorker";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private const int Parallelism = 8;

    private DateTimeOffset nextPurge;

    /// <summary>One round; the number of attempts made.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        await PurgeAsync(cancellationToken);
        var due = await DueAsync(cancellationToken);
        var attempts = 0;
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(due.GroupBy(d => d.UserId, d => d.Id), parallel, async (account, token) =>
        {
            foreach (var webhookId in account)
            {
                if (await AttemptAsync(account.Key, webhookId, token))
                {
                    Interlocked.Increment(ref attempts);
                }
            }
        });
        return attempts;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (options.Value.Deliver && !stoppingToken.IsCancellationRequested)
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

    // One hook's failure (a damaged row, say) never stops the others.
    private async Task<bool> AttemptAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().RunAsync(userId, webhookId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception.GetType().FullName ?? "unknown");
            return false;
        }
    }

    private async Task<List<(Guid UserId, Guid Id)>> DueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var rows = await context.Webhooks.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.LeasedUntil == null || h.LeasedUntil <= now)
            .Where(h => (h.State == WebhookState.Active && (h.NextAttemptAt == null || h.NextAttemptAt <= now)
                    && context.Samples.IgnoreQueryFilters().Any(s => s.UserId == h.UserId && s.ChangeSeq > h.Cursor))
                || context.WebhookDeliveries.IgnoreQueryFilters().Any(d => d.UserId == h.UserId && d.WebhookId == h.Id && d.Manual && d.Status == WebhookDeliveryStatus.Pending))
            .OrderBy(h => h.NextAttemptAt)
            .Select(h => new { h.UserId, h.Id })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => (r.UserId, r.Id))];
    }

    private async Task PurgeAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (now < nextPurge)
        {
            return;
        }

        nextPurge = now.AddHours(1);
        var before = now - WebhookPolicy.LogRetention;
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        await WebhookIdleNotices.AddAsync(contexts, now, cancellationToken);
        await using var context = contexts.For(null);
        await context.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => d.CreatedAt < before && d.Status != WebhookDeliveryStatus.Pending)
            .ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Delivering webhooks failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
