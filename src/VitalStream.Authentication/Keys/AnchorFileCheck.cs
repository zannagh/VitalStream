// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// At start, when the anchor file is missing or holds no account, the host cannot yet tell a fresh instance from a lost
/// or replaced data volume, on which every account would silently adopt whatever manifest the database holds. Until it
/// can, the anchor counts as lost (<see cref="ManifestAnchors.IsLost"/>: no resets, recoveries or pairing), without
/// holding up the start, so the host stays reachable while the database is not. A background check then asks the
/// database: without accounts, and without markers next to a missing file, the instance is fresh, its anchor file is
/// begun (<see cref="ManifestAnchors.Begin"/>) and nothing is refused any more; otherwise the error is logged, the lost
/// marker written, and, with <see cref="InstanceKeyOptions.RefuseStartWithoutAnchorFile"/> (the default), the host stops.
/// </summary>
public sealed partial class AnchorFileCheck(
    IServiceScopeFactory scopes,
    ManifestAnchors anchors,
    IOptions<InstanceKeyOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<AnchorFileCheck> logger) : BackgroundService
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    // Whether the file was missing when the host started: something may write it before the database answers (a phone
    // adopting its stored manifest), which must not hide the loss.
    private bool missingAtStart;

    // Whether a row-tag or lost marker existed at start, before any background service could write one.
    private bool markersAtStart;

    // Whether the file held no account when the host started: then it vouches for none the database shows.
    private bool withoutAccountsAtStart;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // One that exists but holds nothing usable is lost (and marked so), not fresh.
        missingAtStart = !anchors.FileExists() || !anchors.IsUsable();
        withoutAccountsAtStart = missingAtStart || !anchors.HoldsAccounts();
        if (withoutAccountsAtStart)
        {
            anchors.SetUnconfirmed(true);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(options.Value.AnchorFile))!;
        markersAtStart = File.Exists(Path.Combine(directory, Accounts.RowTagUpgrade.MarkerName)) || anchors.IsLostMarked;

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// True, logged, and marked lost when the anchor file was missing at start (or is missing now) on an instance that
    /// is not fresh: it has any account row, or a row-tag or lost marker next to the anchor file; also when the file
    /// holds no account while the database does. False clears the start's doubt, and begins the file of a fresh instance.
    /// Throws when the database cannot be asked or the file cannot be written.
    /// </summary>
    public async Task<bool> IsMissingAsync(CancellationToken cancellationToken)
    {
        var missing = missingAtStart || !anchors.FileExists() || !anchors.IsUsable();
        if (!missing && !withoutAccountsAtStart && anchors.HoldsAccounts())
        {
            anchors.SetUnconfirmed(false);
            return false;
        }

        // Fresh only when nothing says otherwise: any account row (manifests can be blanked in the database while this
        // runs), or a marker this host family writes next to a missing anchor file, means the file was lost.
        var markers = missing && (markersAtStart || anchors.IsLostMarked);
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        if (!markers && !await context.Users.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            // Before the doubt ends: no account is made, and no row-tag marker written, without an anchor file.
            anchors.Begin();
            anchors.SetUnconfirmed(false);
            return false;
        }

        LogMissing();
        anchors.MarkLost();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var missing = await IsMissingAsync(stoppingToken);
                anchors.CompleteStartCheck();
                if (missing && options.Value.RefuseStartWithoutAnchorFile)
                {
                    LogStopping();
                    lifetime.StopApplication();
                }

                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                LogNotWritten(exception.GetType().FullName ?? "unknown");
                await Task.Delay(RetryAfter, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The database is not reachable yet; the anchor stays doubtful (fail closed) and is asked again.
                await Task.Delay(RetryAfter, stoppingToken);
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The manifest anchor file is missing, or holds no account, although this server was started before or has accounts: resets, recoveries and pairing are refused. Restore the file, or see docs/devices.md#manifest-anchor and docs/hosting.md before going on")]
    private partial void LogMissing();

    [LoggerMessage(EventId = 2, Level = LogLevel.Critical, Message = "Stopping: the manifest anchor file is missing, or holds no account, although this server was started before or has accounts (VitalStream:Keys:RefuseStartWithoutAnchorFile)")]
    private partial void LogStopping();

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Could not write the manifest anchor file of this new server ({ThrownType}): it cannot be claimed until that succeeds; trying again. See docs/hosting.md#the-data-volume")]
    private partial void LogNotWritten(string thrownType);
}
