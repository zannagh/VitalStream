// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// The one-time upgrade to tagged passkey rows: at the first start of a version with <see cref="PasskeyIntegrity"/>, every
/// passkey row without a tag is tagged, and a marker file is written next to the manifest anchors (outside Postgres).
/// Once the marker exists this never runs again, so a row added to the database later without a tag stays refused.
/// Until it has run, untagged passkeys sign nobody in (it runs in the background so a slow database does not hold up
/// the start). Rows present before that first start are trusted as they are: the upgrade cannot tell them apart.
/// </summary>
public sealed partial class PasskeyTagUpgrade(
    IServiceScopeFactory scopes,
    PasskeyIntegrity integrity,
    IOptions<InstanceKeyOptions> options,
    ILogger<PasskeyTagUpgrade> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Passkeys.PasskeyTagUpgrade";

    public const string MarkerName = "passkey-tags-v1.done";

    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Gets the marker file: in the directory of the manifest anchor file.</summary>
    public string MarkerPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.Value.AnchorFile))!, MarkerName);

    /// <summary>Tags the untagged rows and writes the marker, unless the marker exists. Returns whether it ran.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await TagOnceAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public override void Dispose()
    {
        gate.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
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

    private async Task<bool> TagOnceAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(MarkerPath))
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        await using var context = scope.ServiceProvider.GetRequiredService<BoundContextFactory>().For(null);
        var untagged = await context.Passkeys.IgnoreQueryFilters().AsNoTracking().Where(p => p.RowMac == null).ToListAsync(cancellationToken);
        foreach (var passkey in untagged)
        {
            var tag = integrity.Tag(passkey);
            await context.Passkeys.IgnoreQueryFilters().Where(p => p.Id == passkey.Id && p.RowMac == null)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.RowMac, tag), cancellationToken);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
        await File.WriteAllTextAsync(MarkerPath, "passkey rows tagged\n", cancellationToken);
        return true;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Tagging the existing passkeys failed ({ThrownType}); untagged passkeys sign nobody in until a later start succeeds")]
    private partial void LogFailed(string thrownType);
}
