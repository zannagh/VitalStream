// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// At startup, counts the accounts whose keys the server makes (<see cref="KeyAuthority.Server"/>) and still holds, which
/// means a wrapped identity key (the move and a reset clear it). Logs only the number, once. The server-keyed core and the
/// move are removed only when this is 0 on a live instance.
/// </summary>
public sealed partial class ServerKeyedAccountCount(
    IServiceScopeFactory scopes,
    ILogger<ServerKeyedAccountCount> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.ServerKeyedAccountCount";

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        return await context.Users.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(u => u.KeyAuthority == KeyAuthority.Server && u.WrappedIdentityKey != null, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            LogCount(await CountAsync(stoppingToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception.GetType().FullName ?? "unknown");
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Accounts whose keys the server holds: {Count}")]
    private partial void LogCount(int count);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Counting accounts whose keys the server holds failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
