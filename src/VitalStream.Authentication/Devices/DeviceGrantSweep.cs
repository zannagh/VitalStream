// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Every <see cref="Interval"/>: removes device grants whose enrollment never committed (no device row), whose device was
/// unpaired, or whose credential expired more than <see cref="ExpiryGrace"/> ago (an expired phone cannot sign in again;
/// it is paired anew under a new id). Grants younger than <see cref="Settle"/> are left alone, since a grant is recorded
/// before its enrollment commits. The grant file only ever shrinks here; nothing in the database can add to it. Each run
/// first completes held-back unpairings whose account has no reset in the anchor (<see cref="HeldUnpairings.SettleAsync"/>).
/// </summary>
public sealed partial class DeviceGrantSweep(
    DeviceGrants grants,
    HeldUnpairings unpairings,
    ManifestAnchors anchors,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<DeviceGrantSweep> logger)
    : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Devices.DeviceGrantSweep";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public static readonly TimeSpan Settle = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan ExpiryGrace = TimeSpan.FromDays(1);

    public async Task SweepOnceAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using (var settleScope = scopes.CreateAsyncScope())
        {
            await unpairings.SettleAsync(settleScope.ServiceProvider.GetRequiredService<BoundContextFactory>(), now, cancellationToken);
        }

        var due = grants.GrantedBefore(now - Settle);
        if (due.Count == 0)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var ids = due.Select(d => d.DeviceId).ToList();
        var rows = await context.Devices.IgnoreQueryFilters().AsNoTracking()
            .Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.UserId, d.RevokedAt, d.ExpiresAt })
            .ToDictionaryAsync(d => d.Id, cancellationToken);
        foreach (var (deviceId, userId) in due)
        {
            var keep = rows.TryGetValue(deviceId, out var row)
                && row.UserId == userId
                && row.RevokedAt is null
                && row.ExpiresAt + ExpiryGrace > now;
            if (!keep)
            {
                grants.Withdraw(deviceId, userId);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Once the start's anchor file check has run (settling held-back unpairings depends on it), then every interval.
        await anchors.StartCheck.WaitAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }

            await Task.Delay(Interval, time, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Sweeping the device grants failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
