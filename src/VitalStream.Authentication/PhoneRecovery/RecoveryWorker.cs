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
            done += await TryAsync(p => p.GetRequiredService<RecoveryCarryOut>().RunAsync(userId, cancellationToken), cancellationToken);
        }

        foreach (var userId in anchors.DueKitRenewals(time.GetUtcNow(), PendingKitRenewals.Wait))
        {
            done += await TryAsync(p => p.GetRequiredService<PendingKitRenewals>().CarryOutAsync(userId, cancellationToken), cancellationToken);
        }

        // Without waiting for a request of the new phone: only an account with a recovery device can have one.
        foreach (var (deviceId, userId) in grants.RecoveryDevices())
        {
            await TryAsync(
                async p => await p.GetRequiredService<TakeoverSettlement>().SettleAsync(userId, deviceId, cancellationToken) is not null,
                cancellationToken);
        }

        // Every held unpairing, not only the due ones: a request that did not commit still gets its notice.
        foreach (var userId in anchors.DuePhoneUnpairs(time.GetUtcNow(), TimeSpan.Zero))
        {
            done += await TryAsync(p => p.GetRequiredService<KeyPhoneUnpairs>().CarryOutAsync(userId, cancellationToken), cancellationToken);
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

    // One account's part of the pass, 1 when it was carried out: a failure is logged and leaves the others their turn.
    private async Task<int> TryAsync(Func<IServiceProvider, Task<bool>> part, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await part(scope.ServiceProvider) ? 1 : 0;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(exception.GetType().FullName ?? "unknown");
            return 0;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Carrying out due recoveries failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
