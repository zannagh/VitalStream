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
/// trusted as they are: the upgrade cannot tell them apart, hence the notice.
/// </summary>
public sealed partial class RowTagUpgrade(
    IServiceScopeFactory scopes,
    PasskeyIntegrity passkeys,
    AppleAccountIntegrity apple,
    IOptions<InstanceKeyOptions> options,
    TimeProvider time,
    ILogger<RowTagUpgrade> logger) : BackgroundService
{
    public const string Category = "VitalStream.Authentication.Accounts.RowTagUpgrade";

    public const string MarkerName = "row-tags-v1.done";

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
        var contexts = scope.ServiceProvider.GetRequiredService<BoundContextFactory>();
        await using var context = contexts.For(null);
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

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Tagging the existing sign-in rows failed ({ThrownType}); untagged passkeys and Apple links sign nobody in until a later start succeeds")]
    private partial void LogFailed(string thrownType);
}
