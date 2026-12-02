// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Key changes that keep the root and identity keys and publish a new manifest: a group rotation (a new key epoch
/// for one group, for example when a credential of that group may have leaked) and the switch to a new queue-signing
/// key. Older group keys stay, sealed under the root key, so data sealed to them stays readable; someone who already
/// holds an old key keeps what they could read (accepted residual), new data is sealed to the new key. Both need the
/// session's unlocked keys and run as one transaction inside the execution strategy, safe to repeat.
/// </summary>
public sealed class KeyManifestUpdates(
    BoundContextFactory contexts,
    KeyVault vault,
    InstanceKeys instance,
    ManifestAnchors anchors,
    CredentialRewraps rewraps,
    TimeProvider time)
{
    /// <summary>
    /// Rotates <paramref name="group"/>. The new key joins this session's keys; the account's other sessions are
    /// locked, since they do not hold it. Every live credential that may read the group gets the new key too. False
    /// when the session is not unlocked or the keys changed meanwhile.
    /// </summary>
    public async Task<bool> RotateGroupAsync(Guid userId, Guid sessionId, TypeGroup group, CancellationToken cancellationToken)
    {
        var (user, rows) = await LoadAsync(userId, cancellationToken);
        if (user?.IdentityPublicKey is null)
        {
            return false;
        }

        var epoch = rows.Where(r => r.Group == group).Select(r => r.GroupEpoch).DefaultIfEmpty(0).Max() + 1;
        Key? key = GroupKeys.Create();
        try
        {
            var slot = RootSealSlot.Group(userId, user.KeyEpoch, TypeGroupNames.NameOf(group), epoch);
            if (!vault.TryUse(sessionId, userId, k => k.AreCurrentFor(user) ? k.RootKey.SealPrivateKey(key, slot) : null, out var sealedKey)
                || sealedKey is null)
            {
                return false;
            }

            var row = new GroupKey { UserId = userId, Group = group, GroupEpoch = epoch, PublicKey = GroupKeys.PublicKeyBytes(key), WrappedPrivateKey = sealedKey };
            var notice = NoticeRows.New(userId, NoticeKind.GroupRotated, time.GetUtcNow(), group);
            Key held = key;
            if (!await PublishAsync(user, sessionId, row, notice, c => rewraps.AddAsync(c, sessionId, user, group, epoch, held, cancellationToken), cancellationToken))
            {
                return false;
            }

            // Locked first, as after every key change: unlocks still running read the keys without the new group key.
            vault.LockOthers(userId, sessionId);
            if (vault.TryUse(sessionId, userId, k => Hand(k, group, epoch, held), out _))
            {
                key = null;
            }

            return true;
        }
        finally
        {
            key?.Dispose();
        }
    }

    /// <summary>
    /// Publishes a manifest with the instance's current queue-signing key if the stored one lists another (the operator
    /// replaced the key file's <c>qsk</c>). Runs after an unlock; phones accept a new queue-signing key within one key epoch.
    /// </summary>
    public async Task RefreshQueueSigningKeyAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var (user, _) = await LoadAsync(userId, cancellationToken);
        var stored = user is null ? null : ManifestRows.Stored(user);
        if (user is null || stored is null || stored.QueueSigningPublicKey.AsSpan().SequenceEqual(instance.QueueSigningPublicKey))
        {
            return;
        }

        await PublishAsync(user, sessionId, null, NoticeRows.New(userId, NoticeKind.QueueSigningKeyChanged, time.GetUtcNow()), null, cancellationToken);
    }

    /// <summary>
    /// Turns context data on or off by publishing a manifest that lists the location and device group keys, or leaves
    /// them out. The signed manifest is the switch phones and the upload check read, so it needs the unlocked session;
    /// a database writer cannot turn it on. False when the session is not unlocked or the keys changed meanwhile.
    /// </summary>
    public async Task<bool> SetContextDataAsync(Guid userId, Guid sessionId, bool enabled, CancellationToken cancellationToken)
    {
        var (user, rows) = await LoadAsync(userId, cancellationToken);
        if (user?.IdentityPublicKey is null)
        {
            return false;
        }

        // An account older than context data has no keys for its groups: turning it on creates them, as a rotation adds
        // a missing group. Each is published on its own first (still unlisted), then the switch lists them.
        foreach (var group in new[] { TypeGroup.Location, TypeGroup.Device })
        {
            if (enabled && !rows.Any(r => r.Group == group) && !await RotateGroupAsync(userId, sessionId, group, cancellationToken))
            {
                return false;
            }
        }

        (user, _) = await LoadAsync(userId, cancellationToken);
        return user is not null && await PublishAsync(user, sessionId, null, null, null, cancellationToken, enabled);
    }

    /// <summary>
    /// Whether the account's stored manifest is the anchored one (<see cref="ManifestAnchors.Check"/>) and signed by the
    /// identity key this session unlocked. True when there is none.
    /// </summary>
    private bool StoredIsGenuine(Guid sessionId, User user)
    {
        if (user.Manifest is not { } signed)
        {
            return true;
        }

        try
        {
            if (anchors.Check(user.Id, signed) is null
                || !vault.TryUse(sessionId, user.Id, k => k.IdentityKey!.PublicKey.Export(KeyBlobFormat.RawPublicKey), out var identity))
            {
                return false;
            }

            var claimed = ManifestSigner.Decode(signed);
            ManifestVerifier.Verify(signed, new ManifestPin(user.Id, identity!, claimed.KeyEpoch, claimed.Counter, SHA256.HashData(signed)), time.GetUtcNow());
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool Hand(UnlockedKeys keys, TypeGroup group, int epoch, Key key)
    {
        keys.Add(group, epoch, key);
        return true;
    }

    private static GroupKey Copy(GroupKey g) => new()
    {
        UserId = g.UserId,
        Group = g.Group,
        GroupEpoch = g.GroupEpoch,
        PublicKey = g.PublicKey,
        WrappedPrivateKey = g.WrappedPrivateKey,
    };

    private async Task<(User? User, List<GroupKey> Rows)> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return (user, await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken));
    }

    // The counter update locks the account's row first, so a concurrent change of the same account waits, then sees
    // this one's rows. A repeat after a lost commit reply finds its own group key and reports success.
    private async Task<bool> PublishAsync(
        User user,
        Guid sessionId,
        GroupKey? added,
        Notice? notice,
        Func<VitalStreamDbContext, Task<bool>>? alongside,
        CancellationToken cancellationToken,
        bool? contextData = null)
    {
        await using var outer = contexts.For(user.Id);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(user.Id);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var counter = await ManifestRows.NextCounterAsync(context, user.Id, user.KeyEpoch, user.IdentityPublicKey!, time.GetUtcNow(), cancellationToken);
            if (counter is null)
            {
                return false;
            }

            if (contextData is { } switched)
            {
                await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, switched), cancellationToken);
            }

            var rows = await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken);
            if (added is not null)
            {
                if (rows.SingleOrDefault(r => r.Group == added.Group && r.GroupEpoch == added.GroupEpoch) is { } existing)
                {
                    return existing.PublicKey.AsSpan().SequenceEqual(added.PublicKey);
                }

                rows.Add(added);
                context.GroupKeys.Add(Copy(added));
                if (alongside is not null && !await alongside(context))
                {
                    return false;
                }
            }

            var current = await context.Users.AsNoTracking().SingleAsync(cancellationToken);

            // The next manifest takes over the stored one's context switch and cross-signature, so the stored one must be
            // genuine: anything a database writer put there (an older manifest, or a made-up one) stops every publish.
            if (!StoredIsGenuine(sessionId, current))
            {
                return false;
            }

            var stored = ManifestRows.Stored(current);
            if (added is null && contextData is null && stored is not null && stored.QueueSigningPublicKey.AsSpan().SequenceEqual(instance.QueueSigningPublicKey))
            {
                return true;
            }

            var manifest = ManifestRows.Build(current, counter.Value, instance.QueueSigningPublicKey, rows, stored, contextData);
            if (!vault.TryUse(sessionId, user.Id, k => k.AreCurrentFor(current) ? ManifestSigner.Sign(manifest, k.IdentityKey!) : null, out var signed)
                || signed is null)
            {
                return false;
            }

            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, signed), cancellationToken);
            if (notice is not null)
            {
                context.Notices.Add(new Notice { Id = notice.Id, UserId = notice.UserId, Kind = notice.Kind, Group = notice.Group, CreatedAt = notice.CreatedAt });
            }

            await context.SaveChangesAsync(cancellationToken);
            anchors.Propose(user.Id, signed);
            await transaction.CommitAsync(cancellationToken);
            anchors.Confirm(user.Id, signed);
            return true;
        });
    }
}
