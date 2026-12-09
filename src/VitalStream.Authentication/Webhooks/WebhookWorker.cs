// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Looks every few seconds for webhooks that may have something to send. A few accounts are served at a time, each for at
/// most <see cref="WebhookPolicy.AccountTurn"/>, and a round does not wait for the last: a slow target holds up only its
/// own account. The hook that waited longest is next, so failing ones never crowd out others. Once an hour old log rows
/// and counters go, and owners of idle hooks are told.
/// </summary>
public sealed partial class WebhookWorker(IServiceScopeFactory scopes, IOptions<WebhookOptions> options, TimeProvider time, ILogger<WebhookWorker> logger)
    : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Webhooks.WebhookWorker";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private const int Parallelism = 8;

    private const int MaxDue = 200;

    private readonly ConcurrentDictionary<Guid, byte> serving = new();

    private DateTimeOffset nextPurge;

    /// <summary>One round, waited for; the number of attempts made. Tests use it.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken) =>
        (await Task.WhenAll(await StartRoundAsync(cancellationToken))).Sum();

    /// <summary>Starts serving the accounts that are due and not served already, and returns at once.</summary>
    internal async Task<List<Task<int>>> StartRoundAsync(CancellationToken cancellationToken)
    {
        await PurgeAsync(cancellationToken);
        var started = new List<Task<int>>();
        foreach (var account in (await DueAsync(cancellationToken)).GroupBy(d => d.UserId, d => d.Id))
        {
            if (serving.Count >= Parallelism)
            {
                break;
            }

            if (serving.TryAdd(account.Key, 0))
            {
                started.Add(Task.Run(() => ServeAsync(account.Key, [.. account], cancellationToken), CancellationToken.None));
            }
        }

        return started;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (options.Value.Deliver && !stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(Interval, time, stoppingToken);
            try
            {
                await StartRoundAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    private async Task<int> ServeAsync(Guid userId, List<Guid> webhookIds, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var attempts = 0;
        try
        {
            foreach (var webhookId in webhookIds.TakeWhile(_ => Stopwatch.GetElapsedTime(started) < WebhookPolicy.AccountTurn))
            {
                attempts += await AttemptAsync(userId, webhookId, cancellationToken) ? 1 : 0;
            }
        }
        catch (OperationCanceledException)
        {
            // The host stops.
        }
        finally
        {
            serving.TryRemove(userId, out _);
        }

        return attempts;
    }

    // One hook's failure (a damaged row, say) never stops the others; the hook waits before its next turn.
    private async Task<bool> AttemptAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            return await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().RunAsync(userId, webhookId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception.GetType().FullName ?? "unknown");
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<WebhookResults>().FaultAsync(userId, webhookId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception.GetType().FullName ?? "unknown");
        }

        return false;
    }

    private async Task<List<(Guid UserId, Guid Id)>> DueAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var stale = now - WebhookPolicy.ResyncAfter;
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var rows = await context.Webhooks.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.State != WebhookState.Stopped && (h.LeasedUntil == null || h.LeasedUntil <= now))
            .Where(h => (h.State == WebhookState.Active && (h.NextAttemptAt == null || h.NextAttemptAt <= now)
                    && (h.CaughtUpAt <= stale || context.Samples.IgnoreQueryFilters().Any(s => s.UserId == h.UserId && s.ChangeSeq > h.Cursor)))
                || context.WebhookDeliveries.IgnoreQueryFilters().Any(d => d.UserId == h.UserId && d.WebhookId == h.Id && d.Manual
                    && d.Status == WebhookDeliveryStatus.Pending && (d.Event == WebhookEvent.Ping || h.State == WebhookState.Active)))
            .OrderBy(h => h.LastTurnAt != null).ThenBy(h => h.LastTurnAt)
            .Take(MaxDue)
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
        await PhoneMovePause.StopOverdueAsync(contexts, now, cancellationToken);
        await ManagementKeyExpiry.SweepAsync(contexts, scope.ServiceProvider.GetRequiredService<CredentialRevocation>(), now, cancellationToken);
        await using var context = contexts.For(null);
        await WebhookFreshness.SweepAsync(context, now, cancellationToken);

        var windows = now.AddDays(-2);
        await context.WebhookUsages.IgnoreQueryFilters().Where(u => u.WindowStart < windows).ExecuteDeleteAsync(cancellationToken);
        await context.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => d.CreatedAt < before && d.Status != WebhookDeliveryStatus.Pending)
            .ExecuteDeleteAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Delivering webhooks failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
