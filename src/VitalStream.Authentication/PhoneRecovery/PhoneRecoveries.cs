// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The recovery of a lost phone (docs/phone-keys.md, recovery). The recovery device sends a change 4 that the old identity
/// key cross-signed (the recovery code opened RK, RK the identity key), names the device as the phone, and proves the
/// code against its stored verifier; it then waits 24 hours, announced to the web and the old phone, either of which may
/// cancel it. A freeze does not stop it: proving the code is the one change it lets through. After the wait the intake
/// takes the change 4, the new seals are stored with it, the recovery device becomes the phone, and every other phone is
/// unpaired. The anchor holds the change 4's hash and the time, so the database alone neither shortens nor swaps it.
/// </summary>
public sealed class PhoneRecoveries(
    BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants, TimeProvider time)
{
    public static readonly TimeSpan Wait = TimeSpan.FromHours(24);

    public async Task<RecoveryResult> RequestAsync(Guid userId, Guid deviceId, RecoveryRequest? request, CancellationToken cancellationToken)
    {
        if (request is not { Manifest.Length: > 0 and <= 64 * 1024, Code.Length: RecoveryVerifier.CodeSize, Seals: not null, Recovery: not null })
        {
            return new RecoveryResult(RecoveryOutcome.BadRequest);
        }

        if (!grants.IsRecovery(deviceId, userId))
        {
            return RecoveryResult.Refused("not_recovery_device");
        }

        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => AttemptAsync(userId, deviceId, request, cancellationToken));
    }

    public override string ToString() => nameof(PhoneRecoveries);

    /// <summary>Cancels the waiting recovery, from any device of the account; false when none waits.</summary>
    public async Task<bool> CancelAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => CancelOnceAsync(userId, cancellationToken));
    }

    private async Task<bool> CancelOnceAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var row = await context.PhoneRecoveries.SingleOrDefaultAsync(cancellationToken);
        if (row is null && anchors.RecoveryOf(userId) is null)
        {
            return false;
        }

        anchors.EndRecovery(userId);
        await context.PhoneRecoveries.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryCancelled, time.GetUtcNow()));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<RecoveryResult> AttemptAsync(Guid userId, Guid deviceId, RecoveryRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new RecoveryResult(RecoveryOutcome.NotPhoneAccount);
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return new RecoveryResult(RecoveryOutcome.Unavailable);
        }

        var (manifest, reason) = Verify(request, head.Pin, deviceId, now);
        reason ??= await ProvesCodeAsync(context, request, head.Pin, userId, cancellationToken) ? null : "code";
        reason ??= PhoneMoveSeals.Rows(userId, manifest!, request.Seals, request.Recovery) is null ? "seals" : null;
        if (reason is not null)
        {
            return RecoveryResult.Refused(reason);
        }

        var hash = SHA256.HashData(request.Manifest!);
        if (await context.PhoneRecoveries.AsNoTracking().SingleOrDefaultAsync(cancellationToken) is { } waiting)
        {
            return waiting.ManifestHash.AsSpan().SequenceEqual(hash)
                ? new RecoveryResult(RecoveryOutcome.Waiting, waiting.RequestedAt + Wait)
                : RecoveryResult.Refused("pending");
        }

        anchors.RecordRecovery(userId, Convert.ToHexStringLower(hash), now);
        context.PhoneRecoveries.Add(new PhoneRecoveryRow
        {
            UserId = userId, DeviceId = deviceId, ManifestHash = hash, Request = JsonSerializer.SerializeToUtf8Bytes(request), RequestedAt = now,
        });
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryRequested, now, deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RecoveryResult(RecoveryOutcome.Waiting, now + Wait);
    }

    // A change 4 after the pinned manifest, naming this device as the phone.
    private static (PhoneManifest? Manifest, string? Reason) Verify(RecoveryRequest request, PhoneManifestPin pin, Guid deviceId, DateTimeOffset now)
    {
        try
        {
            var manifest = PhoneManifestVerifier.Verify(request.Manifest!, pin, now).Manifest;
            return manifest.Change != KeyChange.RotationForCause ? (null, "change")
                : manifest.Phones.Count != 1 || manifest.Phones[0].PhoneId != deviceId ? (null, "phone")
                : (manifest, null);
        }
        catch (PhoneManifestException exception)
        {
            return (null, exception.Refusal.ToString());
        }
    }

    // The code against the verifier of the current key epoch's recovery seal; the server never stores the code.
    private static async Task<bool> ProvesCodeAsync(
        VitalStreamDbContext context, RecoveryRequest request, PhoneManifestPin pin, Guid userId, CancellationToken cancellationToken)
    {
        var seal = await context.PhoneKeySeals.AsNoTracking()
            .SingleOrDefaultAsync(s => s.IsRecovery && s.KeyEpoch == pin.KeyEpoch, cancellationToken);
        return seal is { RecoveryId: { } recoveryId, Verifier: { } verifier } && RecoveryVerifier.Matches(request.Code, userId, recoveryId, verifier);
    }
}
