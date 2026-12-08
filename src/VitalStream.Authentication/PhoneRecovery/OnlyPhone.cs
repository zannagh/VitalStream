// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Makes one device the account's phone and unpairs every other, in the caller's transaction: after a recovery, or a move
/// to a new phone. The device grant file, outside Postgres, is written before the commit, as at pairing.
/// </summary>
public static class OnlyPhone
{
    public static async Task MakeAsync(
        VitalStreamDbContext context, DeviceGrants grants, Guid userId, Guid deviceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(grants);
        foreach (var device in await context.Devices.Where(d => d.RevokedAt == null).ToListAsync(cancellationToken))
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
    }
}
