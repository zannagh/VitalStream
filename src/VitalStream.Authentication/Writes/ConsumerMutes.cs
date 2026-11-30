// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The owner's switch on the phone against a consumer that asks too often: muting a credential refuses its waiting writes
/// (<see cref="WriteRejection.Muted"/>) and every new one until it is unmuted. Only a phone that may get writes (see
/// <see cref="SealableDevices"/>) can flip it, for a credential of its own account. Under the account lock, like the
/// queue, so a write queued meanwhile is either refused or caught by the mute.
/// </summary>
public sealed class ConsumerMutes(BoundContextFactory contexts, DeviceGrants devices, TimeProvider time)
{
    /// <summary>False when the phone may not do this, or the account has no such credential.</summary>
    public async Task<bool> SetAsync(Guid userId, Guid deviceId, Guid credentialId, bool mute, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var now = time.GetUtcNow();
            var device = await context.Devices.AsNoTracking().Active(now).SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken);
            if (device is null || !devices.Allows(device))
            {
                return false;
            }

            var updated = await context.ApiCredentials.Where(c => c.Id == credentialId)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.MutedAt, mute ? now : null), cancellationToken);
            if (updated == 0)
            {
                return false;
            }

            if (mute)
            {
                await context.WriteQueue
                    .Where(w => w.CredentialId == credentialId && (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased))
                    .ExecuteUpdateAsync(
                        u => u.SetProperty(w => w.Status, WriteStatus.Rejected).SetProperty(w => w.Rejection, WriteRejection.Muted).SetProperty(w => w.LeaseExpiresAt, (DateTimeOffset?)null),
                        cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
