// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// Enrols the first phone of an account that waits for one (<see cref="PhoneSetupAccount"/>) with a setup code: the code
/// is spent, the device row, its notice and the account's move to <see cref="AccountState.PhonePaired"/> are written in
/// one transaction, and the device grant file records the phone as a setup phone before the commit, so it may do nothing
/// but the setup until its first manifest is stored. A retry with the same code and secret (after a lost reply) gets the
/// same device; any other phone presenting a spent code, or any phone once the account has one, is refused.
/// </summary>
public sealed class PhoneSetupEnrollment(
    BoundContextFactory contexts,
    ManifestAnchors anchors,
    DeviceTokenKeys tokens,
    DeviceGrants grants,
    TokenHashes hashes,
    OneTimeTokenIntegrity tokenRows,
    TimeProvider time)
{
    public async Task<EnrollmentResult> EnrolAsync(Enrollment request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!SecretTokens.IsPlausible(request.Code) || !DeviceKeys.IsAcceptable(request.PublicKey)
            || request.SecretHash.Length != DeviceCredential.HashSize)
        {
            return EnrollmentResult.Refused;
        }

        var codeHash = hashes.Code(request.Code);
        OneTimeToken? row;
        await using (var lookup = contexts.For(null))
        {
            row = await lookup.OneTimeTokens.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(t => t.IdHash == codeHash && t.Purpose == TokenPurpose.PhoneSetup, cancellationToken);
        }

        // Whose phone it becomes is the row's owner: it must carry the server's tag over hash, purpose and owner.
        if (row is not { UserId: { } owner } || !tokenRows.Verify(row))
        {
            return EnrollmentResult.Refused;
        }

        await using var outer = contexts.For(owner);
        try
        {
            return await outer.Database.CreateExecutionStrategy()
                .ExecuteAsync(() => AttemptAsync(owner, row, request, cancellationToken));
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return EnrollmentResult.Refused;
        }
    }

    private async Task<EnrollmentResult> AttemptAsync(Guid userId, OneTimeToken code, Enrollment request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);

        // The very row whose tag was checked: same hash and tag, unused and unexpired.
        var claimed = await context.OneTimeTokens
            .Where(t => t.IdHash == code.IdHash && t.RowMac == code.RowMac && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken);
        var holding = await DeviceEnrollment.HoldingSecretAsync(context, tokens, request.SecretHash, cancellationToken);
        if (claimed == 0 || holding is not null)
        {
            // Spent already: by this phone (a retry, maybe after a lost commit reply) or by another one.
            return claimed == 0 && holding is not null && grants.IsSetupPhone(holding.Id, userId)
                ? new EnrollmentResult(EnrollmentOutcome.Enrolled, holding.Id, holding.ExpiresAt)
                : EnrollmentResult.Refused;
        }

        // Only an account that waits for its first phone, as the anchor holds it, and only while it has no phone at all.
        var user = await context.Users.SingleAsync(cancellationToken);
        if (!PhoneSetupAccount.Waits(user, anchors) || await context.Devices.AnyAsync(d => d.RevokedAt == null, cancellationToken))
        {
            return EnrollmentResult.Refused;
        }

        var device = NewDevice(userId, request, now);

        // Recorded outside Postgres before the commit: a setup phone, which may do nothing but the setup.
        grants.GrantSetupPhone(device.Id, userId, device.PublicKey);
        user.AccountState = AccountState.PhonePaired;
        user.AccountStateSince = now;
        context.Devices.Add(device);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.DeviceEnrolled, now, deviceId: device.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new EnrollmentResult(EnrollmentOutcome.Enrolled, device.Id, device.ExpiresAt);
    }

    private Device NewDevice(Guid userId, Enrollment request, DateTimeOffset now)
    {
        var deviceId = Guid.NewGuid();
        return new Device
        {
            Id = deviceId,
            UserId = userId,
            Model = request.Model,
            OsVersion = request.OsVersion,
            PublicKey = request.PublicKey,
            TokenHash = tokens.Stored(deviceId, userId, request.SecretHash),
            CreatedAt = now,
            ExpiresAt = now + DevicePolicy.CredentialLifetime,
        };
    }
}
