// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The switch to a new queue-signing key, which keeps the root and identity keys and publishes a new manifest. It needs
/// the session's unlocked keys and runs as one transaction inside the execution strategy, safe to repeat.
/// </summary>
public sealed class KeyManifestUpdates(
    BoundContextFactory contexts,
    KeyVault vault,
    InstanceKeys instance,
    ManifestAnchors anchors,
    TimeProvider time)
{
    /// <summary>
    /// Publishes a manifest with the instance's current queue-signing key if the stored one lists another (the operator
    /// replaced the key file's <c>qsk</c>). Runs after an unlock; phones accept a new queue-signing key within one key epoch.
    /// </summary>
    public async Task RefreshQueueSigningKeyAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var user = await LoadAsync(userId, cancellationToken);
        var stored = user is null ? null : ManifestRows.Stored(user);
        if (user is null || stored is null || stored.QueueSigningPublicKey.AsSpan().SequenceEqual(instance.QueueSigningPublicKey))
        {
            return;
        }

        await PublishAsync(user, sessionId, NoticeRows.New(userId, NoticeKind.QueueSigningKeyChanged, time.GetUtcNow()), cancellationToken);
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

    private async Task<User?> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
    }

    // The counter update locks the account's row first, so a concurrent change of the same account waits, then sees
    // this one's rows.
    private async Task<bool> PublishAsync(User user, Guid sessionId, Notice notice, CancellationToken cancellationToken)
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

            var rows = await context.GroupKeys.AsNoTracking().ToListAsync(cancellationToken);
            var current = await context.Users.AsNoTracking().SingleAsync(cancellationToken);

            // The next manifest takes over the stored one's context switch and cross-signature, so the stored one must be
            // genuine: anything a database writer put there (an older manifest, or a made-up one) stops every publish.
            if (!StoredIsGenuine(sessionId, current))
            {
                return false;
            }

            var stored = ManifestRows.Stored(current);
            if (stored is not null && stored.QueueSigningPublicKey.AsSpan().SequenceEqual(instance.QueueSigningPublicKey))
            {
                return true;
            }

            var manifest = ManifestRows.Build(current, counter.Value, instance.QueueSigningPublicKey, rows, stored);
            if (!vault.TryUse(sessionId, user.Id, k => k.AreCurrentFor(current) ? ManifestSigner.Sign(manifest, k.IdentityKey!) : null, out var signed)
                || signed is null)
            {
                return false;
            }

            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, signed), cancellationToken);
            context.Notices.Add(new Notice { Id = notice.Id, UserId = notice.UserId, Kind = notice.Kind, Group = notice.Group, CreatedAt = notice.CreatedAt });

            await context.SaveChangesAsync(cancellationToken);
            anchors.Propose(user.Id, signed);
            await transaction.CommitAsync(cancellationToken);
            anchors.Confirm(user.Id, signed);
            return true;
        });
    }
}
