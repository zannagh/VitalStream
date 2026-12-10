// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Devices;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Enrolls a phone with a pairing code: the code is spent, the device row and an enrollment notice are written, all in
/// one transaction. The phone chose its first secret and sent its hash, so a retry after a lost reply (with the same code
/// and hash) is recognised and answered with the same device, while another phone presenting the spent code is refused.
/// </summary>
public sealed class DeviceEnrollment(BoundContextFactory contexts, ManifestAnchors anchors, DeviceTokenKeys tokens, DeviceGrants grants, TokenHashes hashes, OneTimeTokenIntegrity tokenRows, TimeProvider time)
{
    public async Task<EnrollmentResult> EnrollAsync(Enrollment request, CancellationToken cancellationToken)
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
                .SingleOrDefaultAsync(t => t.IdHash == codeHash && t.Purpose == TokenPurpose.Pairing, cancellationToken);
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
            // The secret hash is already some device's: not a fresh random secret, so not accepted.
            return EnrollmentResult.Refused;
        }
    }

    /// <summary>
    /// The account's active phone whose stored secret is this one, if any. The stored value is bound to its device id,
    /// so each of the account's few phones is checked.
    /// </summary>
    internal static async Task<Device?> HoldingSecretAsync(
        VitalStreamDbContext context,
        DeviceTokenKeys tokens,
        byte[] secretHash,
        CancellationToken cancellationToken)
    {
        var devices = await context.Devices.AsNoTracking().Where(d => d.RevokedAt == null).ToListAsync(cancellationToken);
        return devices.FirstOrDefault(d => DeviceCredential.Matches(tokens.Stored(d.Id, d.UserId, secretHash), d.TokenHash));
    }

    private async Task<EnrollmentResult> AttemptAsync(Guid userId, OneTimeToken code, Enrollment request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Taken before anything is counted, so two enrollments cannot both pass the device limit.
        await AccountLock.TakeAsync(context, userId, cancellationToken);

        // The very row whose tag was checked: same hash and tag, unused and unexpired.
        var claimed = await context.OneTimeTokens
            .Where(t => t.IdHash == code.IdHash && t.RowMac == code.RowMac && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken);
        if (claimed == 0)
        {
            // Spent already: by this phone (a retry, maybe after a lost commit reply) or by another one.
            var earlier = await HoldingSecretAsync(context, tokens, request.SecretHash, cancellationToken);
            return earlier is null ? EnrollmentResult.Refused : new EnrollmentResult(EnrollmentOutcome.Enrolled, earlier.Id, earlier.ExpiresAt);
        }

        // A secret one of the account's phones already holds is not a fresh random one.
        if (await HoldingSecretAsync(context, tokens, request.SecretHash, cancellationToken) is not null)
        {
            return EnrollmentResult.Refused;
        }

        // A phone enrolls only into keys the anchor vouches for, never into an identity key planted in the database, and
        // never into an account still in setup: its first phone enrols with a setup code, and nothing may take its place.
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (user.IdentityPublicKey is null || user.AccountState != AccountState.Ready || anchors.IsLost || !anchors.VouchesFor(user))
        {
            return EnrollmentResult.Refused;
        }

        if (await context.Devices.CountAsync(d => d.RevokedAt == null, cancellationToken) >= DevicePolicy.MaxDevices)
        {
            return new EnrollmentResult(EnrollmentOutcome.TooManyDevices);
        }

        var deviceId = Guid.NewGuid();
        var device = new Device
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

        // Recorded outside Postgres before the commit: only this key is ever sealed to for this device.
        grants.Grant(device.Id, userId, device.PublicKey);
        context.Devices.Add(device);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.DeviceEnrolled, now, deviceId: device.Id));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new EnrollmentResult(EnrollmentOutcome.Enrolled, device.Id, device.ExpiresAt);
    }
}
