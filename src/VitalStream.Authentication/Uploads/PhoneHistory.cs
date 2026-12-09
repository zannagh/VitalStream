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
/// The history of an account whose phone holds the keys (docs/phone-keys.md, S3), for the pinned phone: how many live
/// samples each group still holds under an older epoch, and their retirement on its signed word. A retirement is bound to
/// what the phone saw (the count and the group's newest change number, <see cref="HistoryRetireSignature"/>), its id is
/// taken once, and its samples carry that id: deleted without a delete request (so no phone's delete cap or device
/// restore counts them) and restored only together (<see cref="RestoreAsync"/>), within the undo window.
/// </summary>
public sealed class PhoneHistory(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    public async Task<(HistoryOutcome Outcome, HistoryStatus? Status)> StatusAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var (outcome, head) = await PinnedAsync(context, userId, deviceId, cancellationToken);
        if (head is null)
        {
            return (outcome, null);
        }

        var groups = new List<HistoryGroup>();
        foreach (var listed in head.Pin.Listed.OrderBy(l => l.Group, StringComparer.Ordinal))
        {
            var group = TypeGroupNames.Parse(listed.Group);
            var older = Older(context, group, listed.GroupEpoch);
            var types = await older.GroupBy(s => s.Type).OrderBy(g => g.Key)
                .Select(g => new OlderType(g.Key, g.Min(s => s.StartUs))).ToListAsync(cancellationToken);
            groups.Add(new HistoryGroup(
                listed.Group, listed.GroupEpoch, await older.CountAsync(cancellationToken), await HighWaterAsync(context, group, cancellationToken), types));
        }

        return (HistoryOutcome.Done, new HistoryStatus(head.Pin.KeyEpoch, groups));
    }

    public Task<(HistoryOutcome Outcome, int Retired)> RetireAsync(Guid userId, Guid deviceId, HistoryRetireRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return LockedAsync(userId, context => RetireLockedAsync(context, userId, deviceId, request, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Brings back exactly the samples of one retirement (the owner's), all of them or none: refused once restored, outside
    /// the undo window, or when any of its samples was purged. Only a restore that happens records <c>RestoredAt</c>.
    /// </summary>
    public Task<(HistoryOutcome Outcome, int Restored)> RestoreAsync(Guid userId, Guid retirementId, CancellationToken cancellationToken) =>
        LockedAsync(userId, async context =>
        {
            var retirement = await context.HistoryRetirements.SingleOrDefaultAsync(r => r.Id == retirementId, cancellationToken);
            var now = time.GetUtcNow();
            var refused = retirement switch
            {
                null => HistoryOutcome.NotFound,
                { RestoredAt: not null } => HistoryOutcome.AlreadyRestored,
                _ when retirement.RetiredAt < now - DeviceDeletes.UndoWindow => HistoryOutcome.Expired,
                _ => (HistoryOutcome?)null,
            };
            var rows = context.Samples.Where(s => s.RetirementId == retirementId);
            refused ??= await rows.AnyAsync(s => s.Ciphertext == null, cancellationToken) ? HistoryOutcome.Purged : null;
            if (refused is { } refusal)
            {
                return (refusal, 0);
            }

            var restored = await rows.ExecuteUpdateAsync(
                u => u.SetProperty(s => s.DeletedAt, (DateTimeOffset?)null).SetProperty(s => s.RetirementId, (Guid?)null), cancellationToken);
            retirement!.RestoredAt = now;
            await context.SaveChangesAsync(cancellationToken);
            return (HistoryOutcome.Done, restored);
        }, cancellationToken);

    /// <summary>The account's retirements still within the undo window, newest first, for the owner to find the undo.</summary>
    public async Task<IReadOnlyList<RetirementView>> RecentAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var since = time.GetUtcNow() - DeviceDeletes.UndoWindow;
        var rows = await context.HistoryRetirements.AsNoTracking().Where(r => r.RetiredAt >= since)
            .OrderByDescending(r => r.RetiredAt).ToListAsync(cancellationToken);
        return [.. rows.Select(r => new RetirementView(
            r.Id, TypeGroupNames.NameOf(r.Group), r.Retired, r.RetiredAt, r.RetiredAt + DeviceDeletes.UndoWindow, r.RestoredAt))];
    }

    /// <summary>
    /// For the owner's page: per group the phone's newest manifest lists, how many live records are under that epoch and how
    /// many still under an older one. Empty unless the account is phone-keyed and its manifest is vouched for.
    /// </summary>
    public async Task<IReadOnlyList<HistoryProgress>> ProgressAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return [];
        }

        // The epochs the phone's newest manifest lists, as the anchor vouches for it: the server's key rows follow only
        // once the phone uploaded under them.
        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return [];
        }

        var progress = new List<HistoryProgress>();
        foreach (var listed in head.Pin.Listed.OrderBy(l => l.Group, StringComparer.Ordinal))
        {
            var group = TypeGroupNames.Parse(listed.Group);
            var older = await Older(context, group, listed.GroupEpoch).CountAsync(cancellationToken);
            var live = await context.Samples.CountAsync(s => s.Group == group && s.DeletedAt == null, cancellationToken);
            progress.Add(new HistoryProgress(listed.Group, live - older, older));
        }

        return progress;
    }

    /// <summary>The group's live samples under an epoch older than <paramref name="groupEpoch"/>.</summary>
    internal static IQueryable<Sample> Older(VitalStreamDbContext context, TypeGroup group, long groupEpoch)
    {
        var epoch = (int)groupEpoch;
        var olderKeys = context.DataKeys.Where(k => k.Group == group && k.GroupEpoch < epoch).Select(k => k.Id);
        return context.Samples.Where(s => s.Group == group && s.DeletedAt == null && olderKeys.Contains(s.DataKeyId));
    }

    private async Task<(HistoryOutcome Outcome, int Retired)> RetireLockedAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, HistoryRetireRequest request, CancellationToken cancellationToken)
    {
        var (outcome, head) = await PinnedAsync(context, userId, deviceId, cancellationToken);
        if (head is null)
        {
            return (outcome, 0);
        }

        var pin = head.Pin;
        if (pin.KeyEpoch != request.KeyEpoch || !pin.Listed.Any(l => l.Group == request.Group && l.GroupEpoch == request.GroupEpoch))
        {
            return (HistoryOutcome.StaleEpoch, 0);
        }

        var terms = new HistoryRetirementTerms(
            request.RetirementId, request.Group!, request.GroupEpoch, request.KeyEpoch, request.Count, request.HighWaterSeq, request.AtMs);
        var now = time.GetUtcNow();
        if (!HistoryRetireSignature.IsValid(pin.Phone.UploadPublicKey, userId, terms, request.Signature, now))
        {
            return (HistoryOutcome.BadSignature, 0);
        }

        if (await context.HistoryRetirements.IgnoreQueryFilters().AnyAsync(r => r.Id == request.RetirementId, cancellationToken))
        {
            return (HistoryOutcome.Used, 0);
        }

        // Exactly what the phone saw: a sample sealed again, uploaded or deleted since changes either, and nothing goes.
        var group = TypeGroupNames.Parse(request.Group!);
        var older = Older(context, group, request.GroupEpoch);
        if (await older.CountAsync(cancellationToken) != request.Count || await HighWaterAsync(context, group, cancellationToken) != request.HighWaterSeq)
        {
            return (HistoryOutcome.Changed, 0);
        }

        var retired = await older.ExecuteUpdateAsync(
            u => u.SetProperty(s => s.DeletedAt, now).SetProperty(s => s.RetirementId, request.RetirementId), cancellationToken);
        context.HistoryRetirements.Add(new HistoryRetirement
        {
            Id = request.RetirementId, UserId = userId, Group = group, GroupEpoch = (int)request.GroupEpoch, KeyEpoch = request.KeyEpoch,
            Retired = retired, HighWaterSeq = request.HighWaterSeq, DeviceId = deviceId, RetiredAt = now,
        });
        if (retired > 0)
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.HistoryRetired, now, group: group, deviceId: deviceId));
        }

        await context.SaveChangesAsync(cancellationToken);
        return (HistoryOutcome.Done, retired);
    }

    // The newest phone manifest the anchor vouches for, asked by the phone it pins.
    private async Task<(HistoryOutcome Outcome, PhoneManifestHead? Head)> PinnedAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return (HistoryOutcome.NotPhoneAccount, null);
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return (HistoryOutcome.Unanchored, null);
        }

        return head.Pin.Phone.PhoneId == deviceId ? (HistoryOutcome.Done, head) : (HistoryOutcome.NotAllowed, null);
    }

    private async Task<(HistoryOutcome Outcome, int Count)> LockedAsync(
        Guid userId, Func<VitalStreamDbContext, Task<(HistoryOutcome Outcome, int Count)>> body, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var result = await body(context);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    private static async Task<long> HighWaterAsync(VitalStreamDbContext context, TypeGroup group, CancellationToken cancellationToken) =>
        await context.Samples.Where(s => s.Group == group).MaxAsync(s => (long?)s.ChangeSeq, cancellationToken) ?? 0;
}
