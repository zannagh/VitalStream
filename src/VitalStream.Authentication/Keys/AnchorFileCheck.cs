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
/// At start, when the anchor file is missing although accounts already have manifests (the file was lost, or the data
/// volume replaced), every account would silently adopt whatever manifest the database holds. That is logged as an
/// error; with <see cref="InstanceKeyOptions.RefuseStartWithoutAnchorFile"/> the host does not start at all. Warning
/// only, the check runs in the background so a slow database does not hold up the start.
/// </summary>
public sealed partial class AnchorFileCheck(
    IServiceScopeFactory scopes,
    ManifestAnchors anchors,
    IOptions<InstanceKeyOptions> options,
    ILogger<AnchorFileCheck> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.RefuseStartWithoutAnchorFile && await IsMissingAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "The manifest anchor file (VitalStream:Keys:AnchorFile) is missing although accounts have manifests; see README.");
        }

        await base.StartAsync(cancellationToken);
    }

    /// <summary>True, and logged, when the anchor file is missing while some account has a manifest.</summary>
    public async Task<bool> IsMissingAsync(CancellationToken cancellationToken)
    {
        if (anchors.FileExists())
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        if (!await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Manifest != null, cancellationToken))
        {
            return false;
        }

        LogMissing();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.RefuseStartWithoutAnchorFile)
        {
            return;
        }

        try
        {
            await IsMissingAsync(stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Without a database the host cannot serve anything either; that failure is reported where it happens.
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The manifest anchor file is missing although accounts have manifests: each account will trust its stored manifest once. Restore the file, or see README (manifest anchor) before going on")]
    private partial void LogMissing();
}
