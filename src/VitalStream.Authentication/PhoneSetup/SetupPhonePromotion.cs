// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// Ends the setup grant of the phone that finished setup, whatever it sends next: once the account is ready and the chain
/// the anchor vouches for pins this very phone (the one that signed the genesis), its grant becomes an ordinary phone's.
/// Asked after the genesis commits, and again on <c>setup/complete</c> with any body and on the phone-manifest read, so a
/// commit whose reply was lost (the phone then reads the manifest instead of resending) never leaves the account's only
/// phone held to the setup surface. Repeat-safe.
/// </summary>
public sealed class SetupPhonePromotion(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants)
{
    /// <summary>
    /// The account's head when <paramref name="deviceId"/> is its pinned phone on a ready account and its grant is (now) an
    /// ordinary phone's; null otherwise (nothing changed).
    /// </summary>
    public async Task<PhoneManifestHead?> SettleAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var account = await context.Users.AsNoTracking()
            .Select(u => new { u.AccountState, u.KeyAuthority, u.PhonePin })
            .SingleOrDefaultAsync(cancellationToken);
        if (account is not { AccountState: AccountState.Ready, KeyAuthority: KeyAuthority.Phone, PhonePin: not null })
        {
            return null;
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, account.PhonePin, cancellationToken);
        var device = await context.Devices.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == deviceId && d.RevokedAt == null, cancellationToken);
        if (!vouched || head is null || head.Pin.Phone.PhoneId != deviceId || device is null)
        {
            return null;
        }

        return grants.PromoteSetupPhone(deviceId, userId, device.PublicKey) ? head : null;
    }
}
