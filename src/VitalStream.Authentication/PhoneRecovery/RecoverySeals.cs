// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The recovery seal for the key epoch of the newest manifest the anchor vouches for (docs/phone-keys.md, recovery).
/// Null while the server holds the keys, when the anchor vouches for nothing, or when no seal of that epoch is stored.
/// </summary>
public sealed class RecoverySeals(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants)
{
    /// <summary>
    /// The seal for <paramref name="deviceId"/>: only the account's recovery device and its pinned phone may read it
    /// (<see cref="RecoverySealRead.Forbidden"/> otherwise); null while there is none to give.
    /// </summary>
    public async Task<RecoverySealRead> ReadAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return RecoverySealRead.None;
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return RecoverySealRead.None;
        }

        if (!grants.IsRecovery(deviceId, userId) && head.Pin.Phone.PhoneId != deviceId)
        {
            return new RecoverySealRead(null, Forbidden: true);
        }

        var seal = await context.PhoneKeySeals.AsNoTracking()
            .SingleOrDefaultAsync(s => s.IsRecovery && s.KeyEpoch == head.Pin.KeyEpoch && s.RecoveryId != null, cancellationToken);
        if (seal is null || !seal.PublicKey.AsSpan().SequenceEqual(head.Pin.IdentityPublicKey))
        {
            return RecoverySealRead.None;
        }

        var keys = await context.PhoneKeySeals.AsNoTracking()
            .Where(s => !s.IsRecovery && s.KeyEpoch == head.Pin.KeyEpoch)
            .OrderBy(s => s.Target).ThenBy(s => s.GroupEpoch)
            .Select(s => new MoveSeal(s.Target, s.GroupEpoch, s.PublicKey, s.Sealed))
            .ToListAsync(cancellationToken);

        // A seal above a group's last listed epoch is a key the phone has not added yet (PhoneGroupSeals, the same floor):
        // not a key of this manifest, so a recovery does not carry it on. Seals up to that epoch stay, also of a group a
        // change 0 dropped, so its stored data stays readable after a recovery.
        keys = [.. keys.Where(k => k.Target == "identity" || k.GroupEpoch <= LastListedEpoch(head.Pin, k.Target!))];
        return new RecoverySealRead(
            new RecoverySealView(seal.RecoveryId!.Value, seal.KeyEpoch, seal.PublicKey, seal.Sealed, head.Row.Signed, keys),
            Forbidden: false);
    }

    private static long LastListedEpoch(PhoneManifestPin pin, string group) =>
        pin.Groups.FirstOrDefault(m => m.Group == group)?.GroupEpoch ?? 0;
}
