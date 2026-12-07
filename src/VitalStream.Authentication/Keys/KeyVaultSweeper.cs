// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Every <see cref="Interval"/>, ends vault entries that are idle, too old, or whose session no longer exists (signed
/// out elsewhere, revoked, expired, or ended by a newer sign-in) or whose account's phone holds the keys now, and drops
/// expired account setups. So keys outlive their session, or a move to phone keys, by at most one interval, however the
/// session ended.
/// </summary>
public sealed partial class KeyVaultSweeper(
    IServiceScopeFactory scopes,
    KeyVault vault,
    PendingSetups setups,
    PendingRotations rotations,
    TimeProvider time,
    ILogger<KeyVaultSweeper> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Keys.KeyVaultSweeper";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        setups.Sweep();
        rotations.Sweep();
        vault.Sweep();
        var held = vault.Sessions();
        if (held.Count == 0)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var now = time.GetUtcNow();
        var live = await context.Sessions.IgnoreQueryFilters()
            .Where(s => held.Contains(s.Id) && s.ExpiresAt > now)
            .Where(s => context.Users.IgnoreQueryFilters().Any(u => u.Id == s.UserId && u.KeyAuthority == KeyAuthority.Server))
            .Select(s => s.Id)
            .ToListAsync(cancellationToken);
        foreach (var gone in held.Except(live))
        {
            vault.Lock(gone);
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Sweeping unlocked keys failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
