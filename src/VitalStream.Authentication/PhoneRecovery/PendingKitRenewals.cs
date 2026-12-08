// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// A new kit without proof of the current code (the kit is really lost) waits 24 hours (docs/phone-keys.md, a new kit),
/// announced on the web and the phone. Meanwhile the old recovery seals stay valid, a move to a new phone is refused, a
/// recovery with the old code cancels it (even within the 7 days after the phone cancelled a recovery: the owner's kit can
/// always stop it), the pinned phone can cancel it, and a freeze on the web stops it being carried out. The anchor holds the request's hash and time,
/// so the database alone can neither swap it nor shorten the wait. Once due it goes through the manifest intake under the
/// account's lock, with its phone and freeze rules.
/// </summary>
public sealed class PendingKitRenewals(BoundContextFactory contexts, PhoneManifestIntake intake, ManifestAnchors anchors, TimeProvider time)
{
    public const string PendingReason = "kit_pending";

    public static readonly TimeSpan Wait = TimeSpan.FromHours(24);

    /// <summary>
    /// Deletes the waiting new kit inside the caller's transaction (a recovery with the old code started, or the phone
    /// cancels), with a notice. True when one waited: the caller ends its anchor entry after the commit
    /// (<see cref="ManifestAnchors.EndKitRenewal"/>), so a failed commit leaves the anchor as it was.
    /// </summary>
    public static async Task<bool> CancelInAsync(
        VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(anchors);
        if (anchors.KitRenewalOf(userId) is null && !await context.PhoneKitRenewals.AnyAsync(cancellationToken))
        {
            return false;
        }

        await context.PhoneKitRenewals.ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.KitRenewalCancelled, now));
        return true;
    }

    /// <summary>From the pinned phone, without proof: checks the change against the vouched manifest and holds it 24 hours.</summary>
    public async Task<KitRenewalResult> RequestAsync(Guid userId, Guid deviceId, KitRenewalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => RequestOnceAsync(userId, deviceId, request, cancellationToken));
    }

    /// <summary>The pinned phone cancels its waiting new kit. False when none waits or another device asks.</summary>
    public async Task<bool> CancelAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var row = await context.PhoneKitRenewals.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (row is null || row.DeviceId != deviceId)
            {
                return false;
            }

            await CancelInAsync(context, anchors, userId, time.GetUtcNow(), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            anchors.EndKitRenewal(userId);
            return true;
        });
    }

    /// <summary>What waits for the phone: the change's hash and when it is due; null when nothing waits.</summary>
    public async Task<(byte[] ManifestHash, DateTimeOffset DueAt)?> StatusAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var row = await context.PhoneKitRenewals.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return row is not null && row.DeviceId == deviceId && anchors.KitRenewalOf(userId) is { } waiting
            ? (row.ManifestHash, waiting.RequestedAt + Wait)
            : null;
    }

    /// <summary>Carries out a due new kit through the intake; a request that no longer fits is dropped with a notice.</summary>
    public async Task<bool> CarryOutAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (anchors.KitRenewalOf(userId) is not { } due)
        {
            return false;
        }

        PhoneKitRenewalRow? row;
        await using (var context = contexts.For(userId))
        {
            row = await context.PhoneKitRenewals.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        }

        var request = row is null ? null : Read(row, due);
        var result = request is null ? null : await intake.AcceptWithAsync(
            userId,
            row!.DeviceId,
            request.Manifest!,
            (context, pin) => StoreDueAsync(context, userId, due, request, pin, cancellationToken),
            cancellationToken);
        var done = result?.Outcome == PhoneIntakeOutcome.Accepted;
        anchors.EndKitRenewal(userId);
        if (!done)
        {
            await DropAsync(userId, cancellationToken);
        }

        return done;
    }

    public override string ToString() => nameof(PendingKitRenewals);

    private static KitRenewalRequest? Read(PhoneKitRenewalRow row, PhoneRecoveryAnchor due) =>
        row.DeviceId == due.DeviceId && Convert.ToHexStringLower(SHA256.HashData(row.Request)) == due.RequestHash
            ? JsonSerializer.Deserialize<KitRenewalRequest>(row.Request)
            : null;

    private async Task<KitRenewalResult> RequestOnceAsync(Guid userId, Guid deviceId, KitRenewalRequest request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return new KitRenewalResult(PhoneIntakeResult.Of(PhoneIntakeOutcome.NotPhoneAccount));
        }

        var storedPin = await context.Users.Select(u => u.PhonePin).SingleAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return new KitRenewalResult(PhoneIntakeResult.Of(PhoneIntakeOutcome.Unavailable));
        }

        if (await RefusalAsync(context, userId, deviceId, head.Pin, request, now, cancellationToken) is { } refusal)
        {
            return new KitRenewalResult(PhoneIntakeResult.Refused(refusal));
        }

        var hash = SHA256.HashData(request.Manifest!);
        if (await context.PhoneKitRenewals.AsNoTracking().SingleOrDefaultAsync(cancellationToken) is { } waiting)
        {
            return waiting.ManifestHash.AsSpan().SequenceEqual(hash)
                ? new KitRenewalResult(PhoneIntakeResult.Of(PhoneIntakeOutcome.Accepted), waiting.RequestedAt + Wait)
                : new KitRenewalResult(PhoneIntakeResult.Refused(PendingReason));
        }

        var stored = JsonSerializer.SerializeToUtf8Bytes(request with { Proof = null });
        anchors.RecordKitRenewal(userId, new PhoneRecoveryAnchor(Convert.ToHexStringLower(SHA256.HashData(stored)), deviceId, now));
        context.PhoneKitRenewals.Add(new PhoneKitRenewalRow { UserId = userId, DeviceId = deviceId, ManifestHash = hash, Request = stored, RequestedAt = now });
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.KitRenewalRequested, now, deviceId: deviceId));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new KitRenewalResult(PhoneIntakeResult.Of(PhoneIntakeOutcome.Accepted), now + Wait);
    }

    // Checked now so a bad request fails at once; the intake checks it all again when it is due.
    private async Task<string?> RefusalAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin head, KitRenewalRequest request, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (head.Phone.PhoneId != deviceId)
        {
            return PhoneManifestIntake.NotThePhoneReason;
        }

        if (anchors.PhoneFrozenUntil(userId, now) is not null)
        {
            return PhoneManifestIntake.FrozenReason;
        }

        if (anchors.RecoveryOf(userId) is not null || await context.PhoneRecoveries.AnyAsync(cancellationToken))
        {
            return PhoneKitRenewals.RecoveryWaitingReason;
        }

        try
        {
            var check = PhoneManifestVerifier.Verify(request.Manifest!, head, now);
            return check.Manifest.KeyEpoch <= head.KeyEpoch || check.Manifest.Phones.Any(p => p.PhoneId != deviceId)
                || PhoneMoveSeals.Rows(userId, check.Manifest, request.Seals, request.Recovery) is null
                ? PhoneKitRenewals.SealsReason
                : null;
        }
        catch (PhoneManifestException exception)
        {
            return exception.Refusal.ToString();
        }
    }

    // Under the account's lock, in the intake's transaction: still the request the anchor recorded, and no recovery waiting.
    private async Task<bool> StoreDueAsync(
        VitalStreamDbContext context, Guid userId, PhoneRecoveryAnchor due, KitRenewalRequest request, PhoneManifestPin pin, CancellationToken cancellationToken)
    {
        var row = await context.PhoneKitRenewals.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return row is not null && anchors.KitRenewalOf(userId) == due && Read(row, due) is { } stored
            && stored.Manifest!.AsSpan().SequenceEqual(request.Manifest)
            && anchors.RecoveryOf(userId) is null && !await context.PhoneRecoveries.AnyAsync(cancellationToken)
            && await KitSeals.StoreAsync(context, userId, row.DeviceId, pin, request, time.GetUtcNow(), cancellationToken);
    }

    private async Task DropAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (await context.PhoneKitRenewals.ExecuteDeleteAsync(cancellationToken) > 0)
        {
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.KitRenewalStale, time.GetUtcNow()));
            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
