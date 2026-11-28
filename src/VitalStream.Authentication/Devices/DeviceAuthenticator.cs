// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Authentication.Notices;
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
public sealed class DeviceAuthenticator(BoundContextFactory contexts, DeviceUnpairing unpairing, TimeProvider time)
{
    private const int MaxRounds = 3;

    /// <summary>Checks <paramref name="credential"/> and handles a proposed next secret.</summary>
    /// <param name="credential">The presented <c>vsd_</c> credential.</param>
    /// <param name="nextHash">The hash of the phone's next secret, if it proposes one.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<DeviceAuthResult> AuthenticateAsync(string? credential, byte[]? nextHash, CancellationToken cancellationToken)
    {
        if (!DeviceCredential.TryParse(credential, out var deviceId, out var hash)
            || (nextHash is not null && nextHash.Length != DeviceCredential.HashSize))
        {
            return DeviceAuthResult.Refused;
        }

        for (var round = 0; round < MaxRounds; round++)
        {
            Device? device;
            await using (var lookup = contexts.For(null))
            {
                device = await lookup.Devices.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken);
            }

            if (device is null || device.RevokedAt is not null)
            {
                return DeviceAuthResult.Refused;
            }

            if (await StepAsync(device, hash, nextHash, cancellationToken) is { } result)
            {
                return result;
            }
        }

        return DeviceAuthResult.Refused;
    }

    private static DeviceAuthResult Accepted(Device device) =>
        new(DeviceAuthOutcome.Accepted, device.Id, device.UserId, device.NeedsReconfirm);

    // Null when a conditional update found the row changed meanwhile; the caller reads it again.
    private async Task<DeviceAuthResult?> StepAsync(Device device, byte[] hash, byte[]? nextHash, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var live = now < device.ExpiresAt;
        if (DeviceCredential.Matches(hash, device.PendingTokenHash))
        {
            return !live ? DeviceAuthResult.Refused : await PromoteAsync(device, hash, now, cancellationToken) ? Accepted(device) : null;
        }

        if (DeviceCredential.Matches(hash, device.TokenHash))
        {
            return !live ? DeviceAuthResult.Refused
                : nextHash is null ? Accepted(device)
                : await ProposeAsync(device, hash, nextHash, cancellationToken);
        }

        if (DeviceCredential.Matches(hash, device.RetiredTokenHash))
        {
            if (device.PromotedAt is { } promotedAt && now - promotedAt < DevicePolicy.RetiredGrace)
            {
                return Accepted(device);
            }

            await ReusedAsync(device, cancellationToken);
        }

        return DeviceAuthResult.Refused;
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
            return DeviceAuthResult.Conflict;
        }
    }

    private async Task<DeviceAuthResult> ConflictAsync(Device device, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(device.UserId);
        context.Notices.Add(NoticeRows.New(device.UserId, NoticeKind.DeviceSecretConflict, time.GetUtcNow()));
        await context.SaveChangesAsync(cancellationToken);
        return DeviceAuthResult.Conflict;
    }

    // The last device while a reset is pending stays paired (see DeviceUnpairing); the notice is raised either way.
    private async Task ReusedAsync(Device device, CancellationToken cancellationToken)
    {
        var outcome = await unpairing.UnpairAsync(device.UserId, device.Id, NoticeKind.DeviceSecretReused, cancellationToken);
        if (outcome == UnpairOutcome.LastCanceller)
        {
            await using var context = contexts.For(device.UserId);
            context.Notices.Add(NoticeRows.New(device.UserId, NoticeKind.DeviceSecretReused, time.GetUtcNow()));
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
