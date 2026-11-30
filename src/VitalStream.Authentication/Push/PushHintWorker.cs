// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Push;

/// <summary>
/// Sends the hints <see cref="PushHints"/> asked for, one at a time: looks up the phone's APNs token, only for a phone
/// that may get writes (active and in the device grant file, see <see cref="SealableDevices"/>), sends through <see cref="IPushHintSender"/>, and forgets a token APNs reports gone. A failure drops the
/// hint and logs only the exception's type; the phone still polls.
/// </summary>
public sealed partial class PushHintWorker(
    PushHints hints,
    DeviceGrants devices,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<PushHintWorker> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Push.PushHintWorker";

    public async Task SendOneAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        await using var context = contexts.For(userId);
        var device = await context.Devices.AsNoTracking().Active(time.GetUtcNow())
            .SingleOrDefaultAsync(d => d.Id == deviceId && d.PushToken != null, cancellationToken);

        // The stored token must be the one the granted phone itself bound to its grant, outside the database.
        if (device is null || !devices.Allows(device) || !devices.PushTokenMatches(device.Id, device.UserId, device.PushToken!))
        {
            return;
        }

        var pushToken = device.PushToken!;

        var result = await scope.ServiceProvider.GetRequiredService<IPushHintSender>().SendAsync(pushToken, cancellationToken);
        if (result == PushResult.TokenGone)
        {
            await context.Devices.Where(d => d.Id == deviceId && d.PushToken == pushToken)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, (string?)null), cancellationToken);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (userId, deviceId) in hints.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await SendOneAsync(userId, deviceId, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Sending a push hint failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
