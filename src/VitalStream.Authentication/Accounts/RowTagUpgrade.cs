// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// The one-time upgrade to tagged sign-in rows: at the first start of a version with row tags, every passkey row and
/// Apple link without a tag is tagged (<see cref="PasskeyIntegrity"/>, <see cref="AppleAccountIntegrity"/>), each account
/// that had any gets a <see cref="NoticeKind.SignInMethodsTaggedAtUpgrade"/> notice asking the owner to check them, and a
/// marker file is written next to the manifest anchors (outside Postgres). Once the marker exists this never runs again,
/// so a row added to the database later without a tag stays refused. Until it has run, untagged rows sign nobody in (it
/// runs in the background so a slow database does not hold up the start). Rows present before that first start are
/// trusted as they are: the upgrade cannot tell them apart, hence the notice. On an instance with accounts whose anchor
/// file was missing (or held no account) at start or is marked lost (a replaced data volume, where the marker may be
/// gone rather than never written), it tags nothing unless the operator sets <see cref="InstanceKeyOptions.RetagSignInRows"/>.
/// </summary>
public sealed partial class RowTagUpgrade(
    IServiceScopeFactory scopes,
    PasskeyIntegrity passkeys,
    AppleAccountIntegrity apple,
    ManifestAnchors anchors,
    IOptions<InstanceKeyOptions> options,
    TimeProvider time,
    ILogger<RowTagUpgrade> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.RowTagUpgrade";

    public const string MarkerName = "row-tags-v1.done";

    private readonly SemaphoreSlim gate = new(1, 1);

    // Whether the anchor file existed and knew an account when the host started: then the data volume (and the marker's
    // absence) is the one this instance has always had, so a missing marker means the upgrade never ran.
    private readonly bool anchorFileAtStart = anchors.FileExists() && !anchors.IsLostMarked && anchors.HoldsAccounts();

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
            // The marker next to a missing anchor file means a lost volume, so it waits until a fresh instance has its file.
            await anchors.StartCheck.WaitAsync(stoppingToken);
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
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        await using var context = contexts.For(null);

        // An instance with accounts whose data volume may have been replaced (no anchor file at start, or marked lost)
        // could be one whose marker is gone, not one that never upgraded: tag nothing unless the operator says so.
        if (!anchorFileAtStart && !options.Value.RetagSignInRows && await context.Users.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            LogRefused();
            return false;
        }

        var untaggedPasskeys = await context.Passkeys.IgnoreQueryFilters().AsNoTracking().Where(p => p.RowMac == null).ToListAsync(cancellationToken);
        foreach (var passkey in untaggedPasskeys)
        {
            var tag = passkeys.Tag(passkey);
            await context.Passkeys.IgnoreQueryFilters().Where(p => p.Id == passkey.Id && p.RowMac == null)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.RowMac, tag), cancellationToken);
        }

        var untaggedLinks = await context.AppleAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.RowMac == null).ToListAsync(cancellationToken);
        foreach (var link in untaggedLinks)
        {
            var tag = apple.Tag(link);
            await context.AppleAccounts.IgnoreQueryFilters().Where(a => a.Id == link.Id && a.RowMac == null)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.RowMac, tag), cancellationToken);
        }

        var now = time.GetUtcNow();
        foreach (var userId in untaggedPasskeys.Select(p => p.UserId).Concat(untaggedLinks.Select(a => a.UserId)).Distinct())
        {
            await using var owned = contexts.For(userId);
            owned.Notices.Add(NoticeRows.New(userId, NoticeKind.SignInMethodsTaggedAtUpgrade, now));
            await owned.SaveChangesAsync(cancellationToken);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath)!);
        await File.WriteAllTextAsync(MarkerPath, "sign-in rows tagged\n", cancellationToken);
        return true;
    }

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "Not tagging sign-in rows: the instance has accounts but its anchor file was missing at start or is marked lost; untagged passkeys and Apple links stay refused until the operator sets VitalStream:Keys:RetagSignInRows")]
    private partial void LogRefused();

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Tagging the existing sign-in rows failed ({ThrownType}); untagged passkeys and Apple links sign nobody in until a later start succeeds")]
    private partial void LogFailed(string thrownType);
}
