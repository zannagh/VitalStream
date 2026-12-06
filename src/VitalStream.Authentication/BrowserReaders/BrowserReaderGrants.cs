// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// The account's browser readers: the list for the devices page and the phone, and the stop from the web. A stop from the
/// web carries no proof from the phone, so it only takes rights away: the server drops the wraps and serves nothing for the
/// grant again, and a notice asks the owner to sign its removal on the phone.
/// </summary>
public sealed class BrowserReaderGrants(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>Newest first; null when the account's phone does not hold its keys.</summary>
    public async Task<List<BrowserReaderView>?> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
        {
            return null;
        }

        return await context.BrowserGrants.AsNoTracking()
            .OrderByDescending(g => g.CreatedAt).ThenBy(g => g.Id)
            .Select(g => new BrowserReaderView(g.Id, g.Groups, g.CreatedAt, g.ExpiresAt, g.LastUsedAt, g.StoppedAt, g.CacheOn))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Runs <see cref="BrowserGrantSweep"/> under the account's lock, when the anchor vouches for the newest manifest; the
    /// phone's list calls it first, so readers it removed leave the server's lists too.
    /// </summary>
    public async Task SweepAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
            {
                return;
            }

            var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
            if (await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken) is (true, { } head))
            {
                await BrowserGrantSweep.RunAsync(context, head.Pin, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        });
    }

    public async Task<BrowserStopOutcome> StopAsync(Guid userId, Guid grantId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
            {
                return BrowserStopOutcome.NotPhoneAccount;
            }

            var grant = await context.BrowserGrants.SingleOrDefaultAsync(g => g.Id == grantId, cancellationToken);
            if (grant is null)
            {
                return BrowserStopOutcome.NotFound;
            }

            if (grant.StoppedAt is null)
            {
                var now = time.GetUtcNow();
                grant.StoppedAt = now;
                await context.BrowserGrantWraps.Where(w => w.GrantId == grantId).ExecuteDeleteAsync(cancellationToken);
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.BrowserReaderStopped, now));
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return BrowserStopOutcome.Stopped;
        });
    }

    /// <summary>
    /// Lets the reader keep a sealed cache in its browser, or not (the owner's setting, off by default). A stopped reader
    /// is not found.
    /// </summary>
    public async Task<BrowserCacheOutcome> SetCacheAsync(Guid userId, Guid grantId, bool on, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await BrowserReaderRequests.IsPhoneAccountAsync(context, cancellationToken))
        {
            return BrowserCacheOutcome.NotPhoneAccount;
        }

        var changed = await context.BrowserGrants
            .Where(g => g.Id == grantId && g.StoppedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(g => g.CacheOn, on), cancellationToken);
        return changed == 1 ? BrowserCacheOutcome.Set : BrowserCacheOutcome.NotFound;
    }

    public override string ToString() => nameof(BrowserReaderGrants);
}
