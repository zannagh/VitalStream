// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Makes one device the account's phone and unpairs every other, in the caller's transaction: after a recovery, or a move
/// to a new phone. The device grant file, outside Postgres, is written before the commit, as at pairing. A device that is no
/// longer paired is made nothing: false, and every other phone stays as it was.
/// </summary>
public static class OnlyPhone
{
    public static async Task<bool> MakeAsync(
        VitalStreamDbContext context, DeviceGrants grants, Guid userId, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(grants);
        var live = await context.Devices.Where(d => d.RevokedAt == null).ToListAsync(cancellationToken);
        if (!live.Any(d => d.Id == deviceId))
        {
            return false;
        }

        foreach (var device in live)
        {
            if (device.Id == deviceId)
            {
                grants.Grant(device.Id, userId, device.PublicKey);
                device.ExpiresAt = now + DevicePolicy.CredentialLifetime;
            }
            else
            {
                grants.Withdraw(device.Id, userId);
                device.RevokedAt = now;
            }
        }

        return true;
    }

    /// <summary>After the caller's commit: a held unpairing of a phone this unpaired has nothing left to wait for.</summary>
    public static void EndHeldUnpair(ManifestAnchors anchors, Guid userId, Guid deviceId)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        if (anchors.PhoneUnpairOf(userId) is { } held && held.DeviceId != deviceId)
        {
            anchors.EndPhoneUnpairOf(userId, held.DeviceId);
        }
    }
}
