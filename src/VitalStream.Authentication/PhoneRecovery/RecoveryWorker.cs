// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Every minute, carries out the recoveries, new kits and held unpairings of the phone that holds the keys whose 24 hours
/// the anchor counts as over (<see cref="RecoveryCarryOut"/>, <see cref="PendingKitRenewals"/>, <see cref="KeyPhoneUnpairs"/>),
/// and finishes the takeovers interrupted after their commit (<see cref="TakeoverSettlement"/>).
/// </summary>
public sealed partial class RecoveryWorker(
    IServiceScopeFactory scopes, ManifestAnchors anchors, DeviceGrants grants, TimeProvider time, ILogger<RecoveryWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>One pass; the number carried out.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var done = 0;
        foreach (var userId in anchors.DueRecoveries(time.GetUtcNow(), PhoneRecoveries.Wait))
        {
            await using var scope = scopes.CreateAsyncScope();
            done += await scope.ServiceProvider.GetRequiredService<RecoveryCarryOut>().RunAsync(userId, cancellationToken) ? 1 : 0;
        }

        foreach (var userId in anchors.DueKitRenewals(time.GetUtcNow(), PendingKitRenewals.Wait))
        {
            await using var scope = scopes.CreateAsyncScope();
            done += await scope.ServiceProvider.GetRequiredService<PendingKitRenewals>().CarryOutAsync(userId, cancellationToken) ? 1 : 0;
        }

        // Without waiting for a request of the new phone: only an account with a recovery device can have one.
        foreach (var (deviceId, userId) in grants.RecoveryDevices())
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TakeoverSettlement>().SettleAsync(userId, deviceId, cancellationToken);
        }

        // Every held unpairing, not only the due ones: a request that did not commit still gets its notice.
        foreach (var userId in anchors.DuePhoneUnpairs(time.GetUtcNow(), TimeSpan.Zero))
        {
            await using var scope = scopes.CreateAsyncScope();
            done += await scope.ServiceProvider.GetRequiredService<KeyPhoneUnpairs>().CarryOutAsync(userId, cancellationToken) ? 1 : 0;
        }

        return done;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Carrying out due recoveries failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
