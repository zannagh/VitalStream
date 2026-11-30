// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// After a reset, a device may upload again only once its owner confirmed, on the device, that they want it to upload to
/// the account's new keys (the phone asks for device-owner authentication first). The server cannot see that check; it
/// records the confirmation and raises a notice, so a confirmation nobody made shows up in the web UI. Its suspended
/// entry in <see cref="DeviceGrants"/> is resumed if the stored key still matches the one it enrolled with.
/// </summary>
public sealed class DeviceConfirmation(BoundContextFactory contexts, DeviceGrants grants, TimeProvider time)
{
    /// <summary>False while the account has no keys yet (setup after the reset is not done), so there is nothing to upload to.</summary>
    public async Task<bool> ConfirmAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (!await context.Users.AnyAsync(u => u.IdentityPublicKey != null, cancellationToken))
            {
                return false;
            }

            var confirmed = await context.Devices
                .Where(d => d.Id == deviceId && d.NeedsReconfirm && d.RevokedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, false), cancellationToken);
            if (confirmed == 1)
            {
                // Writes resume only if the stored key is still the one the phone enrolled with.
                var key = await context.Devices.Where(d => d.Id == deviceId).Select(d => d.PublicKey).SingleAsync(cancellationToken);
                grants.Resume(deviceId, userId, key);
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.DeviceConfirmed, time.GetUtcNow(), deviceId: deviceId));
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return true;
        });
    }
}
