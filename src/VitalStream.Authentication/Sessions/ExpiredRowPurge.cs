// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Sessions;

/// <summary>
/// Deletes, every <see cref="Interval"/>, sessions past their absolute or idle end and single-use tokens that are used
/// or expired. These are bulk deletes across users, without loading rows; neither table has a per-user lock to deadlock on.
/// </summary>
public sealed partial class ExpiredRowPurge(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<ExpiredRowPurge> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Sessions.ExpiredRowPurge";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    /// <summary>How long the server's own manifest of an account that moved to phone keys is kept.</summary>
    public static readonly TimeSpan SupersededLifetime = TimeSpan.FromDays(14);

    public async Task PurgeOnceAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var idleSince = now - SessionPolicy.IdleTimeout;
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        await context.Sessions.IgnoreQueryFilters()
            .Where(s => s.ExpiresAt <= now || s.LastSeenAt <= idleSince)
            .ExecuteDeleteAsync(cancellationToken);
        await context.OneTimeTokens.IgnoreQueryFilters()
            .Where(t => t.UsedAt != null || t.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken);

        // The server's own manifest of an account that moved to phone keys is kept for 14 days, then goes.
        var supersededBefore = now - SupersededLifetime;
        await context.Users.IgnoreQueryFilters()
            .Where(u => u.SupersededAt != null && u.SupersededAt <= supersededBefore)
            .ExecuteUpdateAsync(
                u => u.SetProperty(x => x.SupersededManifest, (byte[]?)null).SetProperty(x => x.SupersededAt, (DateTimeOffset?)null),
                cancellationToken);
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Purging expired sessions and tokens failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
