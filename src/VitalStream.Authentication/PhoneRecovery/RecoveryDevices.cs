// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Adds a recovery device to an account whose phone holds its keys (docs/phone-keys.md, recovery): the app on a new or reset
/// phone, signed in with a passkey moments ago. It is recorded outside Postgres as a recovery device, so it may only read
/// the manifest chain, the recovery seal and notices, nothing is ever sealed to it, and it lasts a week. One at a time;
/// the owner and the old phone see a notice.
/// </summary>
public sealed class RecoveryDevices(BoundContextFactory contexts, DeviceTokenKeys tokens, DeviceGrants grants, TimeProvider time)
{
    public async Task<RecoveryDeviceResult> AddAsync(Guid userId, RecoveryDeviceRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { PublicKey: { } publicKey, SecretHash.Length: DeviceCredential.HashSize, Model.Length: > 0 and <= 100, OsVersion.Length: > 0 and <= 50 }
            || !DeviceKeys.IsAcceptable(publicKey))
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.BadRequest);
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => AttemptAsync(userId, request, cancellationToken));
    }

    public override string ToString() => nameof(RecoveryDevices);

    private async Task<RecoveryDeviceResult> AttemptAsync(Guid userId, RecoveryDeviceRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.NotPhoneAccount);
        }

        var live = await context.Devices.AsNoTracking().Where(d => d.RevokedAt == null).Select(d => new { d.Id, d.CreatedAt }).ToListAsync(cancellationToken);
        if (live.Any(d => grants.IsRecovery(d.Id, userId) && now <= d.CreatedAt + RecoveryDevicePolicy.Lifetime))
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.AlreadyOne);
        }

        var deviceId = Guid.NewGuid();
        var device = new Device
        {
            Id = deviceId, UserId = userId, Model = request.Model!, OsVersion = request.OsVersion!, PublicKey = request.PublicKey!,
            TokenHash = tokens.Stored(deviceId, userId, request.SecretHash!), CreatedAt = now, ExpiresAt = now + RecoveryDevicePolicy.Lifetime,
        };
        grants.GrantRecovery(device.Id, userId, device.PublicKey);
        context.Devices.Add(device);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryDeviceAdded, now, deviceId: device.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RecoveryDeviceResult(RecoveryDeviceOutcome.Added, device.Id, device.ExpiresAt);
    }
}
