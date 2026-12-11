// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Adds a recovery device to an account whose phone holds its keys (docs/phone-keys.md, recovery): the app on a new or reset
/// phone, enrolled with the code of the recovery QR the owner's web page showed (<see cref="RecoveryDeviceCodes"/>). It is
/// recorded outside Postgres as a recovery device, so it may only read the manifest chain, the recovery seal and notices,
/// nothing is ever sealed to it, and it lasts a week. One at a time; the owner and the old phone see a notice. A retry with
/// the same code and secret (after a lost reply) gets the same device; any other phone presenting a spent code is refused.
/// </summary>
public sealed class RecoveryDevices(
    BoundContextFactory contexts,
    SingleUseCodes codes,
    DeviceTokenKeys tokens,
    DeviceGrants grants,
    TimeProvider time)
{
    public async Task<RecoveryDeviceResult> EnrolAsync(Enrollment request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!SecretTokens.IsPlausible(request.Code) || !DeviceKeys.IsAcceptable(request.PublicKey)
            || request.SecretHash.Length != DeviceCredential.HashSize)
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.Refused);
        }

        if (await codes.FindAsync(request.Code, TokenPurpose.RecoveryDevice, cancellationToken) is not { UserId: { } owner } row)
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.Refused);
        }

        await using var outer = contexts.For(owner);
        try
        {
            return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => AttemptAsync(owner, row, request, cancellationToken));
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.Refused);
        }
    }

    public override string ToString() => nameof(RecoveryDevices);

    private async Task<RecoveryDeviceResult> AttemptAsync(Guid userId, OneTimeToken code, Enrollment request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.NotPhoneAccount);
        }

        var claimed = await SingleUseCodes.ClaimAsync(context, code, now, cancellationToken);
        var holding = await DeviceEnrollment.HoldingSecretAsync(context, tokens, request.SecretHash, cancellationToken);
        if (!claimed || holding is not null)
        {
            // Spent already: by this phone (a retry, maybe after a lost commit reply) or by another one.
            return !claimed && holding is not null && grants.IsRecovery(holding.Id, userId)
                ? new RecoveryDeviceResult(RecoveryDeviceOutcome.Added, holding.Id, holding.ExpiresAt)
                : new RecoveryDeviceResult(RecoveryDeviceOutcome.Refused);
        }

        // Nothing is committed on the way out, so the code stays usable once the other recovery device is removed.
        var live = await context.Devices.AsNoTracking().Where(d => d.RevokedAt == null).Select(d => new { d.Id, d.CreatedAt }).ToListAsync(cancellationToken);
        if (live.Any(d => grants.IsRecovery(d.Id, userId) && now <= d.CreatedAt + RecoveryDevicePolicy.Lifetime))
        {
            return new RecoveryDeviceResult(RecoveryDeviceOutcome.AlreadyOne);
        }

        var device = NewDevice(userId, request, now);
        grants.GrantRecovery(device.Id, userId, device.PublicKey);
        context.Devices.Add(device);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryDeviceAdded, now, deviceId: device.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RecoveryDeviceResult(RecoveryDeviceOutcome.Added, device.Id, device.ExpiresAt);
    }

    private Device NewDevice(Guid userId, Enrollment request, DateTimeOffset now)
    {
        var deviceId = Guid.NewGuid();
        return new Device
        {
            Id = deviceId, UserId = userId, Model = request.Model, OsVersion = request.OsVersion, PublicKey = request.PublicKey,
            TokenHash = tokens.Stored(deviceId, userId, request.SecretHash), CreatedAt = now, ExpiresAt = now + RecoveryDevicePolicy.Lifetime,
        };
    }
}
