// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// At start, issues a setup token if the instance is unclaimed and writes it to <see cref="SetupOptions.TokenFile"/>,
/// readable by the service user only. The log names only the file. If the database cannot be reached yet, it tries again.
/// </summary>
public sealed partial class SetupTokenIssuer(
    IServiceScopeFactory scopes,
    IOptions<SetupOptions> options,
    TimeProvider time,
    ILogger<SetupTokenIssuer> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.SetupTokenIssuer";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await IssueAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(exception.GetType().FullName ?? "unknown");
            }

            await Task.Delay(RetryDelay, time, stoppingToken);
        }
    }

    private static void WriteOwnerOnly(string path, string token)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Deleted first: the mode below applies only to a file that is created.
        File.Delete(path);
        var stream = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            stream.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var writer = new StreamWriter(path, stream);
        writer.WriteLine(token);
    }

    private async Task IssueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<SetupTokens>();
        var token = await tokens.IssueIfUnclaimedAsync(cancellationToken);
        if (token is null)
        {
            return;
        }

        var path = Path.GetFullPath(options.Value.TokenFile);
        WriteOwnerOnly(path, token);
        LogIssued(path);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "This instance has no owner yet. Claim it with the setup token in {TokenFile}; it is valid for 24 hours")]
    private partial void LogIssued(string tokenFile);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Could not issue a setup token ({ThrownType}); trying again")]
    private partial void LogFailed(string thrownType);
}
