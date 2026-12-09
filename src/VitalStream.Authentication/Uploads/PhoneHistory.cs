// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.Uploads;

/// <summary>
/// The history of an account whose phone holds the keys (docs/phone-keys.md, S3): how many live samples each group
/// still holds under an older epoch than the newest phone manifest the anchor vouches for, and their retirement once the
/// pinned phone signs that it uploaded that group's history again (<see cref="HistoryRetireSignature"/>). Retired samples
/// are deleted like a phone's deletes, kept for the undo window, and the owner gets a notice; the daily delete cap does
/// not apply, since only the pinned phone's upload key can ask.
/// </summary>
public sealed class PhoneHistory(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>Per listed group, its epoch and its live samples under older ones; null when not phone-keyed or unvouched.</summary>
    public async Task<IReadOnlyList<HistoryGroup>?> StatusAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (await HeadAsync(context, userId, cancellationToken) is not { } head)
        {
            return null;
        }

        var groups = new List<HistoryGroup>();
        foreach (var listed in head.Pin.Listed.OrderBy(l => l.Group, StringComparer.Ordinal))
        {
            groups.Add(new HistoryGroup(listed.Group, listed.GroupEpoch, await Older(context, listed.Group, listed.GroupEpoch).CountAsync(cancellationToken)));
        }

        return groups;
    }

    public async Task<(HistoryOutcome Outcome, int Retired)> RetireAsync(Guid userId, Guid deviceId, HistoryRetireRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var (outcome, retired) = await RetireLockedAsync(context, userId, deviceId, request, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (outcome, retired);
        });
    }

    private async Task<(HistoryOutcome Outcome, int Retired)> RetireLockedAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, HistoryRetireRequest request, CancellationToken cancellationToken)
    {
        if (await HeadAsync(context, userId, cancellationToken) is not { } head)
        {
            return (await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken) ? HistoryOutcome.Unanchored : HistoryOutcome.NotPhoneAccount, 0);
        }

        var pin = head.Pin;
        if (pin.Phone.PhoneId != deviceId)
        {
            return (HistoryOutcome.NotAllowed, 0);
        }

        if (!pin.Listed.Any(l => l.Group == request.Group && l.GroupEpoch == request.GroupEpoch))
        {
            return (HistoryOutcome.StaleEpoch, 0);
        }

        var now = time.GetUtcNow();
        if (!HistoryRetireSignature.IsValid(pin.Phone.UploadPublicKey, userId, request.Group!, request.GroupEpoch, request.AtMs, request.Signature, now))
        {
            return (HistoryOutcome.BadSignature, 0);
        }

        var retired = await Older(context, request.Group!, request.GroupEpoch).ExecuteUpdateAsync(
            u => u.SetProperty(s => s.DeletedAt, now).SetProperty(s => s.DeleteRequestedAt, now), cancellationToken);
        if (retired > 0)
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.HistoryRetired, now, group: TypeGroupNames.Parse(request.Group!), deviceId: deviceId));
            await context.SaveChangesAsync(cancellationToken);
        }

        return (HistoryOutcome.Retired, retired);
    }

    private async Task<PhoneManifestHead?> HeadAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return null;
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        return vouched ? head : null;
    }

    private static IQueryable<Sample> Older(VitalStreamDbContext context, string groupName, long groupEpoch)
    {
        var group = TypeGroupNames.Parse(groupName);
        var epoch = (int)groupEpoch;
        var olderKeys = context.DataKeys.Where(k => k.Group == group && k.GroupEpoch < epoch).Select(k => k.Id);
        return context.Samples.Where(s => s.Group == group && s.DeletedAt == null && olderKeys.Contains(s.DataKeyId));
    }
}
