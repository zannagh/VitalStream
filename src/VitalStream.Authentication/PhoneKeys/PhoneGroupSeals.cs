// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// The seals of group keys the pinned phone is about to add with a change 0 (docs/phone-keys.md, "Adding a group"): sent
/// before the manifest that lists them, so every resend of that manifest, by whichever flow, finds them stored, and the
/// intake refuses a newly listed group without one (<see cref="PhoneManifestIntake.SealsReason"/>). Only at the pin's key
/// epoch, only for groups the pin does not list, each at a group epoch and key the manifest may still list. A group's
/// earlier unlisted seal of such an epoch is replaced, so a retry with new keys leaves one seal per group; a stored seal of
/// the very same key at the same epoch is kept as it is, so a resend never replaces the seal a recovery reads.
/// </summary>
public sealed class PhoneGroupSeals(BoundContextFactory contexts, ManifestAnchors anchors)
{
    /// <summary>The most seals one request may carry.</summary>
    public const int MaxSeals = 8;

    /// <summary>A seal names a group the pin lists, a group epoch or key it can no longer list, or the identity key.</summary>
    public const string ListedReason = "listed";

    public async Task<PhoneGroupSealsOutcome> StoreAsync(Guid userId, Guid deviceId, IReadOnlyList<MoveSeal>? seals, CancellationToken cancellationToken)
    {
        if (seals is null or { Count: 0 or > MaxSeals } || !seals.All(IsWellFormed)
            || seals.Select(s => s.Target).Distinct(StringComparer.Ordinal).Count() != seals.Count)
        {
            return PhoneGroupSealsOutcome.BadRequest;
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () => await AttemptAsync(userId, deviceId, seals, cancellationToken));
    }

    public override string ToString() => nameof(PhoneGroupSeals);

    private static bool IsWellFormed(MoveSeal seal) =>
        seal is { PublicKey.Length: 32, Sealed.Length: PhoneMoveSeals.SealedSize, GroupEpoch: >= 1 } && TypeGroupNames.TryParse(seal.Target, out _);

    // A group the pin does not list may come back only as a new key one group epoch up, or with the very key it had within
    // this key epoch (KeyHistory's rule); anything else the intake would refuse.
    private static bool MayList(PhoneManifestPin pin, MoveSeal seal)
    {
        if (pin.Listed.Any(g => g.Group == seal.Target))
        {
            return false;
        }

        var mark = pin.Groups.FirstOrDefault(m => m.Group == seal.Target);
        if (mark is not null && mark.KeyEpoch == pin.KeyEpoch && mark.GroupEpoch == seal.GroupEpoch
            && mark.PublicKey.AsSpan().SequenceEqual(seal.PublicKey))
        {
            return true;
        }

        return seal.GroupEpoch > (mark?.GroupEpoch ?? 0)
            && !pin.UsedKeys.Contains(Convert.ToHexStringLower(SHA256.HashData(seal.PublicKey!)));
    }

    private async Task<PhoneGroupSealsOutcome> AttemptAsync(Guid userId, Guid deviceId, IReadOnlyList<MoveSeal> seals, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null
            || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return PhoneGroupSealsOutcome.NotPhoneAccount;
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return PhoneGroupSealsOutcome.Unavailable;
        }

        var pin = head.Pin;
        if (pin.Phone.PhoneId != deviceId)
        {
            return PhoneGroupSealsOutcome.Forbidden;
        }

        if (!seals.All(s => MayList(pin, s)))
        {
            return PhoneGroupSealsOutcome.Refused;
        }

        foreach (var seal in seals)
        {
            await StoreOneAsync(context, userId, pin, seal, cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PhoneGroupSealsOutcome.Stored;
    }

    // An unlisted seal above the group's last listed epoch is an earlier try at adding the group, never history, and is
    // replaced. A row at the seal's own epoch with the very same key (a dropped group's history seal, or a resend) is kept
    // as it is: the server cannot check sealed bytes, so a resend never swaps the seal a recovery reads.
    private static async Task StoreOneAsync(
        VitalStreamDbContext context, Guid userId, PhoneManifestPin pin, MoveSeal seal, CancellationToken cancellationToken)
    {
        var floor = pin.Groups.FirstOrDefault(m => m.Group == seal.Target)?.GroupEpoch ?? 0;
        var rows = context.PhoneKeySeals.Where(s => !s.IsRecovery && s.KeyEpoch == pin.KeyEpoch && s.Target == seal.Target);
        var kept = await rows.AnyAsync(s => s.GroupEpoch == seal.GroupEpoch && s.PublicKey == seal.PublicKey, cancellationToken);
        await rows.Where(s => (s.GroupEpoch > floor || s.GroupEpoch == seal.GroupEpoch) && !(kept && s.GroupEpoch == seal.GroupEpoch))
            .ExecuteDeleteAsync(cancellationToken);
        if (kept)
        {
            return;
        }

        context.PhoneKeySeals.Add(new PhoneKeySealRow
        {
            UserId = userId,
            Id = Guid.NewGuid(),
            KeyEpoch = pin.KeyEpoch,
            Target = seal.Target!,
            GroupEpoch = seal.GroupEpoch,
            PublicKey = seal.PublicKey!,
            Sealed = seal.Sealed!,
        });
    }
}
