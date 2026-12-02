// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Passphrases;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Full rotation (the passphrase may have leaked: for cause, from an unlocked session) and recovery (the passphrase is
/// lost: the recovery code opens the root key). Both make a <see cref="PreparedRotation"/> in the account's place in
/// the Argon2id queue, after the new passphrase passed the strength check, and hold it for the session until the new
/// code's last group is confirmed. The confirmed rotation is saved, unlocks the session with the new keys, and locks
/// the account's other sessions.
/// </summary>
public sealed class KeyRotations(
    BoundContextFactory contexts,
    KdfQueue queue,
    KdfPolicy policy,
    InstanceKeys instance,
    KeyVault vault,
    PassphraseOffers offers,
    PendingRotations pending,
    RotationWriter writer,
    CredentialIntegrity credentialIntegrity,
    ManifestAnchors anchors,
    TimeProvider time)
{
    public async Task<(RotationOutcome Outcome, string? RecoveryCode)> StartRotationAsync(
        Guid userId,
        Guid sessionId,
        string passphrase,
        string? offerToken,
        CancellationToken cancellationToken)
    {
        var (user, rows) = await LoadAsync(userId, sessionId, cancellationToken);
        if (user is null)
        {
            return (RotationOutcome.HeldElsewhere, null);
        }

        var carry = CarryOf(rows!.Value);

        return await PrepareAsync(user, sessionId, () =>
        {
            if (!IsAccepted(user, passphrase, offerToken))
            {
                return (RotationOutcome.TooWeak, null);
            }

            // Keys the session opened before another rotation or recovery are stale: refuse rather than rotate from them.
            var used = vault.TryUse(
                sessionId,
                userId,
                current => current.AreCurrentFor(user) ? Rotate(user, current, passphrase, true, NoticeKind.KeysRotated, carry) : default((PreparedRotation, string)?),
                out var made);
            return used && made is not null ? (RotationOutcome.Prepared, made) : (RotationOutcome.NoKeys, null);
        }, cancellationToken);
    }

    /// <summary>
    /// Starts a recovery with <paramref name="code"/>. <paramref name="mayTry"/> says whether the account may make
    /// another guess now; <paramref name="onFailure"/> charges a wrong code to it.
    /// </summary>
    public async Task<(RotationOutcome Outcome, string? RecoveryCode)> StartRecoveryAsync(
        Guid userId,
        Guid sessionId,
        RecoveryCode code,
        string passphrase,
        string? offerToken,
        Func<bool> mayTry,
        Action onFailure,
        CancellationToken cancellationToken)
    {
        // Without the anchor file, nothing outside the database says which keys are the account's: no recovery.
        if (anchors.IsLost)
        {
            return (RotationOutcome.KeysMismatch, null);
        }

        var (user, rows) = await LoadAsync(userId, sessionId, cancellationToken);
        var wrap = rows?.Wraps.SingleOrDefault(w => w.Kind == KeyWrapKind.Recovery && w.KeyEpoch == user!.KeyEpoch);
        if (user is null || wrap is null)
        {
            return (user is null ? RotationOutcome.HeldElsewhere : RotationOutcome.NoKeys, null);
        }

        var started = await PrepareAsync(user, sessionId, () =>
        {
            if (!IsAccepted(user, passphrase, offerToken))
            {
                return (RotationOutcome.TooWeak, null);
            }

            return mayTry() ? Recover(user, rows!.Value, wrap, code, passphrase, onFailure) : (RotationOutcome.AccountLimited, null);
        }, cancellationToken);
        if (started.Outcome == RotationOutcome.WrongCode)
        {
            await NoteAsync(NoticeRows.New(userId, NoticeKind.RecoveryFailed, time.GetUtcNow()), cancellationToken);
        }

        return started;
    }

    /// <summary>Saves the session's rotation once the last group matches, and unlocks the session with the new keys.</summary>
    public async Task<KeyConfirmOutcome> ConfirmAsync(Guid userId, Guid sessionId, string? lastGroup, CancellationToken cancellationToken)
    {
        var confirmed = pending.Confirm(sessionId, userId, lastGroup, out var dropped);
        if (confirmed is null)
        {
            return dropped ? KeyConfirmOutcome.StartAgain : KeyConfirmOutcome.TryAgain;
        }

        using var rotation = confirmed.Keys;
        if (!await writer.SaveAsync(confirmed, cancellationToken))
        {
            return KeyConfirmOutcome.KeysChanged;
        }

        // Locked first: every unlock of the account still running read the old keys and must not store them. The
        // session's own ticket is taken before the new keys are read, so a sign-out meanwhile wins over storing them.
        vault.LockOthers(userId, sessionId);
        var ticket = vault.BeginUnlock();
        try
        {
            await using var context = contexts.For(userId);
            var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
            var groups = await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken);
            var keys = UnlockedKeys.Open(rotation.TakeRootKey(), user, groups, anchors);
            if (!vault.Store(sessionId, userId, keys, ticket))
            {
                return KeyConfirmOutcome.SavedSessionLocked;
            }

            // Signed out while the keys were made: sign-out ends the row before it locks, so a gone row means the
            // lock may already have passed, and this session must not keep the keys.
            if (!await SessionLiveness.IsLiveAsync(context, sessionId, time.GetUtcNow(), cancellationToken))
            {
                vault.Lock(sessionId);
                return KeyConfirmOutcome.SavedSessionLocked;
            }

            return KeyConfirmOutcome.Saved;
        }
        finally
        {
            vault.EndUnlock(ticket);
        }
    }

    // Repeat-safe: a repeat after a lost commit reply finds the notice by its id.
    private async Task NoteAsync(Notice notice, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(notice.UserId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(notice.UserId);
            if (!await context.Notices.AnyAsync(n => n.Id == notice.Id, cancellationToken))
            {
                context.Notices.Add(new Notice { Id = notice.Id, UserId = notice.UserId, Kind = notice.Kind, CreatedAt = notice.CreatedAt });
                await context.SaveChangesAsync(cancellationToken);
            }
        });
    }

    private bool IsAccepted(User user, string passphrase, string? offerToken) =>
        offers.WasOffered(user.Id, passphrase, offerToken) || PassphrasePolicy.IsStrongEnough(passphrase, user.Name);

    private (PreparedRotation Rotation, string RecoveryCode) Rotate(User user, UnlockedKeys current, string passphrase, bool forCause, NoticeKind notice, CarryInput carry) =>
        PreparedRotation.Create(user, current, passphrase, instance.Pepper, policy.Target, forCause, notice, carry);

    private CarryInput CarryOf((List<GroupKey> Groups, List<KeyWrap> Wraps, List<ApiCredential> Credentials) rows) =>
        new(rows.Credentials, rows.Wraps, credentialIntegrity);

    private (RotationOutcome Outcome, (PreparedRotation Rotation, string RecoveryCode)? Made) Recover(
        User user,
        (List<GroupKey> Groups, List<KeyWrap> Wraps, List<ApiCredential> Credentials) rows,
        KeyWrap wrap,
        RecoveryCode code,
        string passphrase,
        Action onFailure)
    {
        RootKey? rootKey;
        try
        {
            var header = new WrapHeader(user.Id, wrap.Id, wrap.KeyEpoch);
            if (!RootKeyWraps.TryUnwrapWithRecoveryCode(header, code, new WrappedKey(wrap.Salt, wrap.Nonce, wrap.Ciphertext), out rootKey))
            {
                onFailure();
                return (RotationOutcome.WrongCode, null);
            }
        }
        catch (CryptographicException)
        {
            return (RotationOutcome.NoKeys, null);
        }

        try
        {
            using var current = UnlockedKeys.Open(rootKey, user, rows.Groups, anchors);
            return (RotationOutcome.Prepared, Rotate(user, current, passphrase, false, NoticeKind.RecoveryUsed, CarryOf(rows)));
        }
        catch (CryptographicException)
        {
            return (RotationOutcome.KeysMismatch, null);
        }
    }

    private async Task<(RotationOutcome Outcome, string? RecoveryCode)> PrepareAsync(
        User user,
        Guid sessionId,
        Func<(RotationOutcome Outcome, (PreparedRotation Rotation, string RecoveryCode)? Made)> work,
        CancellationToken cancellationToken)
    {
        var (status, result) = await queue.RunAsync(user.Id, KdfJob.Unlock, work, cancellationToken);
        if (status != KdfQueueStatus.Done)
        {
            return (status == KdfQueueStatus.AccountBusy ? RotationOutcome.AccountBusy : RotationOutcome.TimedOut, null);
        }

        var (outcome, made) = result;
        if (made is not { } prepared)
        {
            return (outcome, null);
        }

        return pending.TryAdd(sessionId, prepared.Rotation) ? (RotationOutcome.Prepared, prepared.RecoveryCode) : (RotationOutcome.HeldElsewhere, null);
    }

    // Null user: another live session holds a key change. A holder whose session ended is dropped first.
    private async Task<(User? User, (List<GroupKey> Groups, List<KeyWrap> Wraps, List<ApiCredential> Credentials)? Rows)> LoadAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        if (pending.OtherHolder(userId, sessionId) is { } holder)
        {
            if (await SessionLiveness.IsLiveAsync(context, holder, time.GetUtcNow(), cancellationToken))
            {
                return (null, null);
            }

            pending.DropSession(holder);
        }

        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        var groups = await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken);
        var wraps = await context.KeyWraps.AsNoTracking().ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        var credentials = await context.ApiCredentials.AsNoTracking()
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now && c.KeyEpoch == user.KeyEpoch)
            .ToListAsync(cancellationToken);
        return (user, (groups, wraps, credentials));
    }
}
