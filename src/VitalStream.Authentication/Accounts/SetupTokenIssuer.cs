// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Keeps the setup token of an unclaimed instance in <see cref="SetupOptions.TokenFile"/>, readable by the service user
/// only: a fresh one at start, a new one whenever the current one has expired, and no file once the instance is claimed.
/// The log names only the file. Database errors are retried on the next round.
/// </summary>
public sealed partial class SetupTokenIssuer(
    IServiceScopeFactory scopes,
    IOptions<SetupOptions> options,
    TimeProvider time,
    ILogger<SetupTokenIssuer> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.SetupTokenIssuer";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>One round. <paramref name="replaceLive"/> is set at start, when the old token is no longer known.</summary>
    /// <returns>True once the instance is claimed: then nothing is left to do.</returns>
    public async Task<bool> RunOnceAsync(bool replaceLive, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<SetupTokens>();
        var outcome = await tokens.IssueIfUnclaimedAsync(replaceLive, cancellationToken);
        var path = Path.GetFullPath(options.Value.TokenFile);
        if (outcome.Claimed)
        {
            SetupTokenFile.Delete(path);
        }
        else if (outcome.Token is not null)
        {
            SetupTokenFile.Write(path, outcome.Token);
            LogIssued(path);
        }

        return outcome.Claimed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var first = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunOnceAsync(first, stoppingToken))
                {
                    return;
                }

                first = false;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }

            await Task.Delay(Interval, time, stoppingToken);
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "This instance has no owner yet. Claim it with the setup token in {TokenFile}; it is valid for 24 hours")]
    private partial void LogIssued(string tokenFile);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Could not issue a setup token ({ThrownType}); trying again")]
    private partial void LogFailed(string thrownType);
}
