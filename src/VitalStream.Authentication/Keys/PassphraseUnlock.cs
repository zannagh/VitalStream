// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Unlocks a session with the passphrase: Argon2id in the account's place in the <see cref="KdfQueue"/>, the root key,
/// then every key checked against its public key, then into the <see cref="KeyVault"/>. A wrap below the current KDF
/// target is replaced by a stronger one in the same run. The caller's limit is checked, and a failure charged, inside
/// the account's queue place, so concurrent guesses for one account cannot slip past the count.
/// </summary>
public sealed partial class PassphraseUnlock(
    BoundContextFactory contexts,
    KdfQueue queue,
    KdfPolicy policy,
    InstanceKeys instance,
    KeyVault vault,
    KeyManifestUpdates manifests,
    ManifestAnchors anchors,
    TimeProvider time,
    ILogger<PassphraseUnlock> logger)
{
    /// <summary>
    /// Unlocks <paramref name="sessionId"/> of <paramref name="userId"/>. <paramref name="mayTry"/> says whether the
    /// account may make another guess now; <paramref name="onFailure"/> charges a wrong passphrase to it.
    /// </summary>
    public async Task<UnlockOutcome> UnlockAsync(
        Guid userId,
        Guid sessionId,
        string passphrase,
        Func<bool> mayTry,
        Action onFailure,
        CancellationToken cancellationToken)
    {
        var ticket = vault.BeginUnlock();
        try
        {
            return await UnlockAsync(userId, sessionId, passphrase, mayTry, onFailure, ticket, cancellationToken);
        }
        finally
        {
            vault.EndUnlock(ticket);
        }
    }

    private static KeyWrap Copy(KeyWrap w) => new()
    {
        Id = w.Id,
        UserId = w.UserId,
        Kind = w.Kind,
        KeyEpoch = w.KeyEpoch,
        Kdf = w.Kdf,
        PepperId = w.PepperId,
        Salt = w.Salt,
        Nonce = w.Nonce,
        Ciphertext = w.Ciphertext,
    };

    private async Task<UnlockOutcome> UnlockAsync(
        Guid userId,
        Guid sessionId,
        string passphrase,
        Func<bool> mayTry,
        Action onFailure,
        long ticket,
        CancellationToken cancellationToken)
    {
        var (outcome, stored) = await LoadAsync(userId, cancellationToken);
        if (stored is null)
        {
            return outcome;
        }

        var (status, attempt) = await queue.RunAsync(
            userId,
            KdfJob.Unlock,
            () => Attempt(stored, passphrase, mayTry, onFailure),
            cancellationToken);
        if (status != KdfQueueStatus.Done)
        {
            return status == KdfQueueStatus.AccountBusy ? UnlockOutcome.AccountBusy : UnlockOutcome.TimedOut;
        }

        if (attempt!.Keys is not { } keys)
        {
            return attempt.Outcome;
        }

        try
        {
            if (attempt.Rewrap is not null)
            {
                await ReplaceWrapAsync(stored.Wrap.Id, attempt.Rewrap, cancellationToken);
            }
        }
        catch
        {
            keys.Dispose();
            throw;
        }

        if (!vault.Store(sessionId, userId, keys, ticket))
        {
            return UnlockOutcome.LockedMeanwhile;
        }

        // Signed out while Argon2id ran: sign-out ends the row before it locks, so a gone row means the lock may already
        // have passed, and the ended session must not keep the keys.
        await using (var context = contexts.For(userId))
        {
            if (!await SessionLiveness.IsLiveAsync(context, sessionId, time.GetUtcNow(), cancellationToken))
            {
                vault.Lock(sessionId);
                return UnlockOutcome.LockedMeanwhile;
            }
        }

        await manifests.RefreshQueueSigningKeyAsync(userId, sessionId, cancellationToken);
        return UnlockOutcome.Unlocked;
    }

    private async Task<(UnlockOutcome Outcome, StoredKeys? Stored)> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(cancellationToken);

        // An account whose phone holds the keys has nothing the passphrase opens: refused before any Argon2id work.
        if (user?.IdentityPublicKey is null || user.KeyAuthority == KeyAuthority.Phone)
        {
            return (UnlockOutcome.NotSetUp, null);
        }

        var wrap = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Passphrase && w.KeyEpoch == user.KeyEpoch)
            .SingleOrDefaultAsync(cancellationToken);
        var kdf = wrap is null ? null : KdfPolicy.FromJson(wrap.Kdf);
        if (wrap is null || kdf is null || !IsAllowed(kdf) || wrap.PepperId != instance.Pepper.Id)
        {
            return (UnlockOutcome.WrapUnusable, null);
        }

        var groups = await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken);
        return (UnlockOutcome.Unlocked, new StoredKeys(user, wrap, kdf, groups));
    }

    private UnlockAttempt Attempt(StoredKeys stored, string passphrase, Func<bool> mayTry, Action onFailure)
    {
        if (!mayTry())
        {
            return new UnlockAttempt(UnlockOutcome.AccountLimited);
        }

        var (user, wrap, kdf, _) = stored;
        RootKey? rootKey;
        try
        {
            var header = new WrapHeader(user.Id, wrap.Id, wrap.KeyEpoch);
            var wrapped = new WrappedKey(wrap.Salt, wrap.Nonce, wrap.Ciphertext);
            if (!RootKeyWraps.TryUnwrapWithPassphrase(header, passphrase, kdf, instance.Pepper, wrapped, out rootKey))
            {
                onFailure();
                return new UnlockAttempt(UnlockOutcome.WrongPassphrase);
            }
        }
        catch (CryptographicException)
        {
            // A malformed wrap or a failed Argon2id run (such as an allocation) is not a wrong guess.
            return new UnlockAttempt(UnlockOutcome.WrapUnusable);
        }

        UnlockedKeys keys;
        try
        {
            keys = UnlockedKeys.Open(rootKey, user, stored.Groups, anchors);
        }
        catch (CryptographicException)
        {
            LogKeysMismatch();
            return new UnlockAttempt(UnlockOutcome.KeysMismatch);
        }

        try
        {
            return new UnlockAttempt(UnlockOutcome.Unlocked, keys, policy.NeedsRewrap(kdf) ? Rewrap(keys.RootKey, wrap, passphrase) : null);
        }
        catch
        {
            keys.Dispose();
            throw;
        }
    }

    private KeyWrap Rewrap(RootKey rootKey, KeyWrap old, string passphrase)
    {
        var id = Guid.NewGuid();
        var wrapped = RootKeyWraps.WrapWithPassphrase(rootKey, new WrapHeader(old.UserId, id, old.KeyEpoch), passphrase, instance.Pepper, policy.Target);
        return new KeyWrap
        {
            Id = id,
            UserId = old.UserId,
            Kind = KeyWrapKind.Passphrase,
            KeyEpoch = old.KeyEpoch,
            Kdf = KdfPolicy.ToJson(policy.Target),
            PepperId = instance.Pepper.Id,
            Salt = wrapped.Salt,
            Nonce = wrapped.Nonce,
            Ciphertext = wrapped.Ciphertext,
        };
    }

    // Repeat-safe: an attempt after a lost commit reply finds the new wrap and stops; one that finds the old wrap gone
    // (replaced meanwhile) keeps the other one.
    private async Task ReplaceWrapAsync(Guid oldId, KeyWrap fresh, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(fresh.UserId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(fresh.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await context.KeyWraps.AnyAsync(w => w.Id == fresh.Id, cancellationToken)
                || await context.KeyWraps.Where(w => w.Id == oldId).ExecuteDeleteAsync(cancellationToken) == 0)
            {
                return;
            }

            context.KeyWraps.Add(Copy(fresh));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    private static bool IsAllowed(KdfParameters kdf)
    {
        try
        {
            kdf.EnsureAllowed();
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "An account's stored keys do not match their public keys")]
    private partial void LogKeysMismatch();
}
