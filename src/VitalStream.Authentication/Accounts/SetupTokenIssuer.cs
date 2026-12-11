// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.PhoneSetup;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Keeps the setup token of an unclaimed instance in <see cref="SetupOptions.TokenFile"/>, readable by the service user
/// only: a fresh one at start, a new one whenever the current one has expired, and no file once the instance is claimed.
/// The log names only the file. Database errors are retried on the next round. With phone setup on, the issuer keeps
/// watching after the claim: the sweeper of unfinished setups can delete the owner, and then a new token is written.
/// </summary>
public sealed partial class SetupTokenIssuer(
    IServiceScopeFactory scopes,
    IOptions<SetupOptions> options,
    IOptions<PhoneSetupOptions> phoneSetup,
    TimeProvider time,
    ILogger<SetupTokenIssuer> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.SetupTokenIssuer";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>After a failed round: soon, so that a token whose file could not be written is replaced quickly.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

    // Set when a token was committed but its file could not be written: nobody knows that token, so the next round
    // replaces it even though it is still live.
    private volatile bool mustReplace;

    /// <summary>One round. <paramref name="replaceLive"/> is set at start, when the old token is no longer known.</summary>
    /// <returns>True once the instance is claimed: then nothing is left to do.</returns>
    public async Task<bool> RunOnceAsync(bool replaceLive, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<SetupTokens>();
        var outcome = await tokens.IssueIfUnclaimedAsync(replaceLive || mustReplace, cancellationToken);
        var path = Path.GetFullPath(options.Value.TokenFile);
        if (outcome.Claimed)
        {
            mustReplace = false;
            SetupTokenFile.Delete(path);
        }
        else if (outcome.Token is not null)
        {
            mustReplace = true;
            SetupTokenFile.Write(path, outcome.Token);
            mustReplace = false;
            LogIssued(path);
        }

        return outcome.Claimed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var first = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = Interval;
            try
            {
                if (await RunOnceAsync(first, stoppingToken) && !phoneSetup.Value.Enabled)
                {
                    return;
                }

                first = false;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
                delay = RetryInterval;
            }

            await Task.Delay(delay, time, stoppingToken);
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
