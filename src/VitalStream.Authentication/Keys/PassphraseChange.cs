// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Passphrases;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Changes the passphrase of an unlocked session: the root key is wrapped again under the new passphrase (Argon2id in
/// the queue, strength checked there too), and in one transaction the old passphrase wraps go and the new one comes.
/// No other key changes; the recovery code stays valid. The account's other sessions are locked and must unlock with
/// the new passphrase. The caller requires a recent passphrase (step-up).
/// </summary>
public sealed class PassphraseChange(
    BoundContextFactory contexts,
    KdfQueue queue,
    KdfPolicy policy,
    InstanceKeys instance,
    KeyVault vault,
    PassphraseOffers offers,
    TimeProvider time)
{
    public async Task<PassphraseChangeOutcome> ChangeAsync(
        Guid userId,
        Guid sessionId,
        string passphrase,
        string? offerToken,
        CancellationToken cancellationToken)
    {
        await using var read = contexts.For(userId);
        var user = await read.Users.AsNoTracking().SingleAsync(cancellationToken);
        var wrapId = Guid.NewGuid();
        var header = new WrapHeader(userId, wrapId, user.KeyEpoch);
        var (status, wrapped) = await queue.RunAsync(
            userId,
            KdfJob.Unlock,
            () => Wrap(user, sessionId, header, passphrase, offerToken),
            cancellationToken);
        if (status != KdfQueueStatus.Done)
        {
            return status == KdfQueueStatus.AccountBusy ? PassphraseChangeOutcome.AccountBusy : PassphraseChangeOutcome.TimedOut;
        }

        if (wrapped.Outcome != PassphraseChangeOutcome.Changed)
        {
            return wrapped.Outcome;
        }

        var row = new KeyWrap
        {
            Id = wrapId,
            UserId = userId,
            Kind = KeyWrapKind.Passphrase,
            KeyEpoch = user.KeyEpoch,
            Kdf = KdfPolicy.ToJson(policy.Target),
            PepperId = instance.Pepper.Id,
            Salt = wrapped.Key!.Salt,
            Nonce = wrapped.Key.Nonce,
            Ciphertext = wrapped.Key.Ciphertext,
        };
        if (!await ReplaceAsync(user, row, cancellationToken))
        {
            return PassphraseChangeOutcome.NotUnlocked;
        }

        vault.LockOthers(userId, sessionId);
        return PassphraseChangeOutcome.Changed;
    }

    private (PassphraseChangeOutcome Outcome, WrappedKey? Key) Wrap(User user, Guid sessionId, WrapHeader header, string passphrase, string? offerToken)
    {
        if (!offers.WasOffered(user.Id, passphrase, offerToken) && !PassphrasePolicy.IsStrongEnough(passphrase, user.Name))
        {
            return (PassphraseChangeOutcome.TooWeak, null);
        }

        // Keys a session opened before a rotation or recovery would wrap the old root key and lock the owner out.
        var used = vault.TryUse(
            sessionId,
            user.Id,
            k => k.AreCurrentFor(user) ? RootKeyWraps.WrapWithPassphrase(k.RootKey, header, passphrase, instance.Pepper, policy.Target) : null,
            out var wrapped);
        return used && wrapped is not null ? (PassphraseChangeOutcome.Changed, wrapped) : (PassphraseChangeOutcome.NotUnlocked, null);
    }

    // The account's row is locked first, so a rotation or a move to phone keys running at the same time waits or makes
    // this one refuse: only an account whose server keys are still those of the session gets a new passphrase wrap. A
    // repeat after a lost commit reply finds the new wrap and stops.
    private async Task<bool> ReplaceAsync(User user, KeyWrap row, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(user.Id);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(user.Id);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var epoch = await AccountLock.TakeForServerKeysAsync(context, user.Id, cancellationToken);
            if (await context.KeyWraps.AnyAsync(w => w.Id == row.Id, cancellationToken))
            {
                return true;
            }

            var identity = await context.Users.Select(u => u.IdentityPublicKey).SingleAsync(cancellationToken);
            if (epoch != user.KeyEpoch || identity is null || !identity.AsSpan().SequenceEqual(user.IdentityPublicKey))
            {
                return false;
            }

            await context.KeyWraps.Where(w => w.Kind == KeyWrapKind.Passphrase).ExecuteDeleteAsync(cancellationToken);
            context.KeyWraps.Add(new KeyWrap
            {
                Id = row.Id, UserId = row.UserId, Kind = row.Kind, KeyEpoch = row.KeyEpoch, Kdf = row.Kdf,
                PepperId = row.PepperId, Salt = row.Salt, Nonce = row.Nonce, Ciphertext = row.Ciphertext,
            });
            context.Notices.Add(NoticeRows.New(user.Id, NoticeKind.PassphraseChanged, time.GetUtcNow()));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
