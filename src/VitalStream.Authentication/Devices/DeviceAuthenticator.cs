// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>
/// Checks a device credential and rotates it in two phases. The phone proposes the hash of its next secret along with a
/// request made with the current one; the server stores it as pending and the current secret stays valid. The first
/// request made with the pending secret promotes it: the current one becomes the retired one, accepted for
/// <see cref="DevicePolicy.RetiredGrace"/> more for requests still in flight, and can no longer propose a successor.
/// Proposing the same hash again changes nothing, so retries and parallel syncs are harmless; proposing a different one
/// while the first is unused is refused with a notice. The retired secret after its grace means a copy of it is in other
/// hands: the device is unpaired and a notice is raised. Every change is one conditional statement; one that loses a race
/// is evaluated again against the row it lost to.
/// </summary>
public sealed class DeviceAuthenticator(
    BoundContextFactory contexts,
    DeviceUnpairing unpairing,
    DeviceTokenKeys tokens,
    DeviceGrants grants,
    ManifestAnchors anchors,
    TakeoverSettlement takeovers,
    TimeProvider time)
{
    private const int MaxRounds = 3;

    /// <summary>Checks <paramref name="credential"/> and handles a proposed next secret.</summary>
    /// <param name="credential">The presented <c>vsd_</c> credential.</param>
    /// <param name="nextHash">The hash of the phone's next secret, if it proposes one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<DeviceAuthResult> AuthenticateAsync(string? credential, byte[]? nextHash, CancellationToken cancellationToken)
    {
        if (!DeviceCredential.TryParse(credential, out var deviceId, out var presented)
            || (nextHash is not null && nextHash.Length != DeviceCredential.HashSize))
        {
            return DeviceAuthResult.Unknown;
        }

        for (var round = 0; round < MaxRounds; round++)
        {
            if (await RoundAsync(deviceId, presented, nextHash, cancellationToken) is { } result)
            {
                return result;
            }
        }

        return DeviceAuthResult.Refused(deviceId);
    }

    // One read of the row and one step on it; null when the row changed meanwhile and is to be read again.
    private async Task<DeviceAuthResult?> RoundAsync(Guid deviceId, byte[] presented, byte[]? proposed, CancellationToken cancellationToken)
    {
        Device? device;
        var ready = false;
        await using (var lookup = contexts.For(null))
        {
            device = await lookup.Devices.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken);

            // An account whose setup has not finished (or whose row says so) lets its devices do nothing but the setup,
            // whatever the grant file says: it fails closed if the file lost the setup mark or a row was inserted.
            ready = device is not null && await lookup.Users.IgnoreQueryFilters()
                .AnyAsync(u => u.Id == device.UserId && u.AccountState == AccountState.Ready, cancellationToken);
        }

        if (device is null)
        {
            return DeviceAuthResult.Unknown;
        }

        if (await SettleAndCheckAsync(device, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // From here on every hash is in its stored form, keyed and bound to this device and its account.
        var hash = tokens.Stored(device.Id, device.UserId, presented);
        var next = proposed is null ? null : tokens.Stored(device.Id, device.UserId, proposed);
        var result = await StepAsync(device, hash, next, cancellationToken);
        return result is { Outcome: DeviceAuthOutcome.Accepted } && !ready ? result with { SetupPhone = true } : result;
    }

    // Finishes an interrupted takeover, then says what turns this device away before its secret is compared; null when
    // nothing does. A revoked device or a deleted account is turned away first, with nothing settled.
    private async Task<DeviceAuthResult?> SettleAndCheckAsync(Device device, CancellationToken cancellationToken)
    {
        if (device.RevokedAt is not null || anchors.IsDeleted(device.UserId))
        {
            return DeviceAuthResult.Refused(device.Id);
        }

        // A takeover interrupted between its commit and the grant file is finished first, whichever phone asks.
        foreach (var (recoveryDevice, _) in grants.RecoveryDevices().Where(d => d.UserId == device.UserId))
        {
            await takeovers.SettleAsync(device.UserId, recoveryDevice, cancellationToken);
        }

        if (!grants.IsRecovery(device.Id, device.UserId) && await takeovers.IsUnclearAsync(device.UserId, cancellationToken))
        {
            return DeviceAuthResult.Unavailable(device.Id);
        }

        // Outside the database too: the device grant file must name this phone for this account with this key, so a
        // row moved to another account (or one the file never recorded) signs in nowhere.
        if (!grants.Names(device.Id, device.UserId, device.PublicKey))
        {
            return DeviceAuthResult.Refused(device.Id);
        }

        // A held-back unpairing lives only as long as the reset or deletion it was held back for, as the anchor records it.
        return grants.IsUnpairPending(device.Id, device.UserId) && !anchors.HoldsCanceller(device.UserId)
            ? DeviceAuthResult.Refused(device.Id)
            : null;
    }

    // A recovery device is good for a week from its creation, whatever its credential's expiry says.
    private DeviceAuthResult Accepted(Device device)
    {
        var recovery = grants.IsRecovery(device.Id, device.UserId);
        return recovery && time.GetUtcNow() > device.CreatedAt + RecoveryDevicePolicy.Lifetime
            ? DeviceAuthResult.Refused(device.Id)
            : new(
                DeviceAuthOutcome.Accepted,
                device.Id,
                device.UserId,
                device.NeedsReconfirm,
                grants.IsUnpairPending(device.Id, device.UserId),
                recovery,
                grants.IsSetupPhone(device.Id, device.UserId));
    }

    // Null when a conditional update found the row changed meanwhile; the caller reads it again.
    private async Task<DeviceAuthResult?> StepAsync(Device device, byte[] hash, byte[]? nextHash, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var live = now < device.ExpiresAt;
        if (DeviceCredential.Matches(hash, device.PendingTokenHash))
        {
            return !live ? DeviceAuthResult.Refused(device.Id) : await PromoteAsync(device, hash, now, cancellationToken) ? Accepted(device) : null;
        }

        if (DeviceCredential.Matches(hash, device.TokenHash))
        {
            return !live ? DeviceAuthResult.Refused(device.Id)
                : nextHash is null ? Accepted(device)
                : await ProposeAsync(device, hash, nextHash, cancellationToken);
        }

        return DeviceCredential.Matches(hash, device.RetiredTokenHash)
            ? await RetiredAsync(device, now, cancellationToken)
            : DeviceAuthResult.Refused(device.Id);
    }

    private async Task<DeviceAuthResult> RetiredAsync(Device device, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (device.PromotedAt is { } promotedAt && now - promotedAt < DevicePolicy.RetiredGrace)
        {
            return Accepted(device);
        }

        await ReusedAsync(device, cancellationToken);
        return DeviceAuthResult.Refused(device.Id);
    }

    private async Task<bool> PromoteAsync(Device device, byte[] hash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(device.UserId);
        var promoted = await context.Devices
            .Where(d => d.Id == device.Id && d.PendingTokenHash == hash && d.RevokedAt == null)
            .ExecuteUpdateAsync(
                u => u.SetProperty(d => d.RetiredTokenHash, d => d.TokenHash)
                    .SetProperty(d => d.TokenHash, d => d.PendingTokenHash!)
                    .SetProperty(d => d.PendingTokenHash, (byte[]?)null)
                    .SetProperty(d => d.PromotedAt, now)
                    .SetProperty(d => d.TokenGeneration, d => d.TokenGeneration + 1)
                    .SetProperty(d => d.ExpiresAt, now + DevicePolicy.CredentialLifetime),
                cancellationToken);
        return promoted == 1;
    }

    private async Task<DeviceAuthResult?> ProposeAsync(Device device, byte[] hash, byte[] nextHash, CancellationToken cancellationToken)
    {
        if (device.PendingTokenHash is { } pending)
        {
            return DeviceCredential.Matches(nextHash, pending) ? Accepted(device) : await ConflictAsync(device, cancellationToken);
        }

        if (DeviceCredential.Matches(nextHash, device.TokenHash) || DeviceCredential.Matches(nextHash, device.RetiredTokenHash))
        {
            return await ConflictAsync(device, cancellationToken);
        }

        await using var context = contexts.For(device.UserId);
        try
        {
            var stored = await context.Devices
                .Where(d => d.Id == device.Id && d.TokenHash == hash && d.PendingTokenHash == null && d.RevokedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.PendingTokenHash, nextHash), cancellationToken);
            return stored == 1 ? Accepted(device) : null;
        }
        catch (Exception e) when ((e as PostgresException ?? e.InnerException as PostgresException)?.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return DeviceAuthResult.Conflict(device.Id);
        }
    }

    // At most one unread conflict notice per device: the account lock makes the check and the insert one step.
    private async Task<DeviceAuthResult> ConflictAsync(Device device, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(device.UserId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(device.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, device.UserId, cancellationToken);
            var unread = await context.Notices.AnyAsync(
                n => n.Kind == NoticeKind.DeviceSecretConflict && n.DeviceId == device.Id && n.ReadAt == null,
                cancellationToken);
            if (!unread)
            {
                context.Notices.Add(NoticeRows.New(device.UserId, NoticeKind.DeviceSecretConflict, time.GetUtcNow(), deviceId: device.Id));
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });
        return DeviceAuthResult.Conflict(device.Id);
    }

    // The last device while a reset is pending stays paired (see DeviceUnpairing); the notice is raised either way.
    private async Task ReusedAsync(Device device, CancellationToken cancellationToken)
    {
        var outcome = await unpairing.UnpairAsync(device.UserId, device.Id, NoticeKind.DeviceSecretReused, cancellationToken);
        if (outcome == UnpairOutcome.LastCanceller)
        {
            await using var context = contexts.For(device.UserId);
            context.Notices.Add(NoticeRows.New(device.UserId, NoticeKind.DeviceSecretReused, time.GetUtcNow(), deviceId: device.Id));
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
