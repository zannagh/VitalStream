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
/// At start, when the anchor file is missing, the host cannot yet tell a fresh instance from a lost or replaced data
/// volume, on which every account would silently adopt whatever manifest the database holds. Until it can, the anchor
/// counts as lost (<see cref="ManifestAnchors.IsLost"/>: no resets, recoveries or pairing), without holding up the start,
/// so the host stays reachable while the database is not. A background check then asks the database: without manifests
/// the instance is fresh and nothing is refused any more; with manifests the error is logged, the lost marker written,
/// and, with <see cref="InstanceKeyOptions.RefuseStartWithoutAnchorFile"/> (the default), the host stops. It also fills
/// in the identity keys of anchor entries written before they were recorded (<see cref="FillIdentityKeysAsync"/>).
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

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // One that exists but holds nothing usable is lost (and marked so), not fresh.
        if (!anchors.FileExists() || !anchors.IsUsable())
        {
            missingAtStart = true;
            anchors.SetUnconfirmed(true);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(options.Value.AnchorFile))!;
        markersAtStart = File.Exists(Path.Combine(directory, Accounts.RowTagUpgrade.MarkerName)) || anchors.IsLostMarked;

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// True, logged, and marked lost when the anchor file was missing at start (or is missing now) on an instance that
    /// is not fresh: it has any account row, or a row-tag or lost marker next to the anchor file. False clears the
    /// start's doubt. Throws when the database cannot be asked.
    /// </summary>
    public async Task<bool> IsMissingAsync(CancellationToken cancellationToken)
    {
        if (!missingAtStart && anchors.FileExists() && anchors.IsUsable())
        {
            anchors.SetUnconfirmed(false);
            return false;
        }

        // Fresh only when nothing says otherwise: any account row (manifests can be blanked in the database while this
        // runs), or a marker this host family writes next to the anchor file, means the file was lost.
        var markers = markersAtStart || anchors.IsLostMarked;
        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        if (!markers && !await context.Users.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            anchors.SetUnconfirmed(false);
            return false;
        }

        LogMissing();
        anchors.MarkLost();
        return true;
    }

    /// <summary>
    /// Fills in the identity key of anchor entries written before it was recorded, from each account's stored manifest
    /// when its hash is the anchored one (otherwise the entry stays without, and refuses key changes until it matches).
    /// </summary>
    public async Task FillIdentityKeysAsync(CancellationToken cancellationToken)
    {
        var missing = anchors.WithoutIdentityKey();
        if (missing.Count == 0)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var manifests = await context.Users.IgnoreQueryFilters()
            .Where(u => missing.Contains(u.Id) && u.Manifest != null)
            .Select(u => new { u.Id, u.Manifest })
            .ToListAsync(cancellationToken);
        foreach (var row in manifests)
        {
            anchors.Check(row.Id, row.Manifest!);
        }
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
                    return;
                }

                await FillIdentityKeysAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The database is not reachable yet; the anchor stays doubtful (fail closed) and is asked again.
                await Task.Delay(RetryAfter, stoppingToken);
            }
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The manifest anchor file is missing although accounts have manifests: resets, recoveries and pairing are refused. Restore the file, or see README (manifest anchor) before going on")]
    private partial void LogMissing();

    [LoggerMessage(EventId = 2, Level = LogLevel.Critical, Message = "Stopping: the manifest anchor file is missing although accounts have manifests (VitalStream:Keys:RefuseStartWithoutAnchorFile)")]
    private partial void LogStopping();
}
