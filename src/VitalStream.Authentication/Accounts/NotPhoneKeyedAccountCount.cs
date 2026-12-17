// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// At startup, counts the accounts that do not read as phone-keyed (<see cref="PhoneKeyedAccount.Rule"/>): server
/// authority, or a manifest the server made still in the row. Such an account is refused wherever the rule decides. Logs
/// only the number, once; it is expected to be 0.
/// </summary>
public sealed partial class NotPhoneKeyedAccountCount(
    IServiceScopeFactory scopes,
    ILogger<NotPhoneKeyedAccountCount> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.NotPhoneKeyedAccountCount";

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);

        // The negation of the rule, in one query so the number is one snapshot.
        return await context.Users.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(u => u.KeyAuthority != KeyAuthority.Phone || u.Manifest != null, cancellationToken);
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Accounts that do not read as phone-keyed: {Count}")]
    private partial void LogCount(int count);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Counting accounts that do not read as phone-keyed failed ({ThrownType})")]
    private partial void LogFailed(string thrownType);
}
