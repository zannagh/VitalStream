// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// With phone setup on, deletes accounts whose setup never finished (never ready, <see cref="User.FirstReadyAt"/> null) for <see cref="Lifetime"/>, counted from when their state last changed. An account that was ever ready, also one a reset sent back to setup, is never swept. It requests
/// their deletion as due, and <see cref="DeletionWorker"/> removes everything of them (user, passkeys, sessions, phones
/// with their grants, setup codes) and leaves the anchor's tombstone. The invite they used stays used. An unfinished
/// owner claim goes the same way; the instance is then unclaimed, and <see cref="SetupTokenIssuer"/> writes a new token.
/// Ready accounts are never touched.
/// </summary>
public sealed partial class UnfinishedAccountSweeper(
    IServiceScopeFactory scopes,
    IOptions<PhoneSetupOptions> options,
    TimeProvider time,
    ILogger<UnfinishedAccountSweeper> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.UnfinishedAccountSweeper";

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        var deletion = scope.ServiceProvider.GetRequiredService<AccountDeletion>();
        var cutoff = time.GetUtcNow() - Lifetime;
        List<Guid> expired;
        await using (var context = contexts.For(null))
        {
            expired = await context.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.AccountState != AccountState.Ready && u.FirstReadyAt == null && u.AccountStateSince <= cutoff)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);
        }

        foreach (var userId in expired)
        {
            try
            {
                if (await deletion.RequestUnfinishedAsync(userId, Lifetime, cancellationToken))
                {
                    LogRequested();
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }

            await Task.Delay(Interval, time, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "An account whose setup did not finish in time is being deleted")]
    private partial void LogRequested();

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Sweeping unfinished accounts failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
