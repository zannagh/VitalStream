// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Saves a confirmed rotation in one transaction: the counter statement claims the account only while it is still in
/// the old key epoch with the old identity key (and locks its row), every group key row gets its new seal, the new
/// epochs are added, the passphrase and recovery wraps are replaced, and the cross-signed manifest and a notice are
/// written. Runs inside the execution strategy; a repeat after a lost commit reply finds the new identity key.
/// </summary>
public sealed class RotationWriter(
    BoundContextFactory contexts,
    InstanceKeys instance,
    ManifestAnchors anchors,
    HeldUnpairings unpairings,
    TimeProvider time)
{
    /// <summary>True when saved; false when the keys changed since the rotation was made.</summary>
    public async Task<bool> SaveAsync(Pending<PreparedRotation> pending, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(pending.Keys.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () => await AttemptAsync(pending.Keys, cancellationToken));
    }

    private async Task<bool> AttemptAsync(PreparedRotation rotation, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(rotation.UserId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var now = time.GetUtcNow();
        var counter = await ManifestRows.NextCounterAsync(context, rotation.UserId, rotation.OldKeyEpoch, rotation.OldIdentityPublicKey, now, cancellationToken);
        if (counter is null)
        {
            var current = await context.Users.Select(u => u.IdentityPublicKey).SingleAsync(cancellationToken);
            var saved = current is not null && current.AsSpan().SequenceEqual(rotation.IdentityPublicKey);
            if (saved)
            {
                // A repeat whose earlier attempt committed but lost its reply: finish what that attempt marked.
                await unpairings.FinishMarkedAsync(context, rotation.UserId, cancellationToken);
            }

            return saved;
        }

        var rows = await context.GroupKeys.ToListAsync(cancellationToken);
        if (!Reseal(rows, rotation.Resealed))
        {
            return false;
        }

        context.GroupKeys.AddRange(rotation.AddedRows());
        await context.KeyWraps
            .Where(w => w.Kind == KeyWrapKind.Passphrase || w.Kind == KeyWrapKind.Recovery)
            .ExecuteDeleteAsync(cancellationToken);
        context.KeyWraps.AddRange(rotation.WrapRows());
        var user = await context.Users.SingleAsync(cancellationToken);
        user.KeyEpoch = rotation.KeyEpoch;
        user.IdentityPublicKey = rotation.IdentityPublicKey;
        user.WrappedIdentityKey = rotation.WrappedIdentityKey;
        user.ContextDataEnabled = false;
        user.ManifestCounter = counter.Value;
        user.Manifest = rotation.SignManifest(counter.Value, instance.QueueSigningPublicKey);
        context.Notices.Add(NoticeRows.New(rotation.UserId, rotation.Notice, now));
        await StopCredentialsAsync(context, rotation, now, cancellationToken);

        // Whoever can rotate or recover holds the keys again, so a pending reset is no longer needed: forgotten in the
        // anchor whatever the database says (a request there is what would let a reset happen).
        anchors.CancelReset(rotation.UserId);
        if (user.ResetDueAt is not null)
        {
            user.ResetDueAt = null;
            context.Notices.Add(NoticeRows.New(rotation.UserId, NoticeKind.ResetCancelled, now));
        }

        // The reset ending ends any unpairing that was held back only for it: unpaired in this transaction, grants after.
        var held = await unpairings.MarkAsync(context, rotation.UserId, now, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        anchors.Propose(rotation.UserId, user.Manifest);
        await transaction.CommitAsync(cancellationToken);
        anchors.Confirm(rotation.UserId, user.Manifest);
        unpairings.Finish(rotation.UserId, held);
        return true;
    }

    // A new root key stops every API credential. The access key of a credential is one secret key under two wrappers,
    // and the server cannot give it a new key without the credential's secret: carrying it over would leave every
    // new-epoch group key readable to anyone holding the old root key and a copy of the database. So the key material
    // of each credential is dropped (its seals, its wrap under the secret and every group wrap), the row stays as a
    // stopped credential (stale: its epoch is the old one), and the owner is told about each by name.
    private static async Task StopCredentialsAsync(VitalStreamDbContext context, PreparedRotation rotation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await MalformedScopes.EmptyAsync(context, rotation.UserId, cancellationToken);
        var stopped = await context.ApiCredentials.Where(c => c.RevokedAt == null && c.KeyEpoch < rotation.KeyEpoch).ToListAsync(cancellationToken);
        foreach (var credential in stopped)
        {
            (credential.AccessWrapNonce, credential.AccessWrapCiphertext, credential.SealedAccessKey) = (null, null, null);
            if (credential.ExpiresAt > now)
            {
                context.Notices.Add(NoticeRows.New(rotation.UserId, StoppedNotice(credential.Scopes), now, credentialId: credential.Id));
            }
        }

        if (stopped.Count > 0)
        {
            await context.KeyWraps.Where(w => w.Kind == KeyWrapKind.Credential).ExecuteDeleteAsync(cancellationToken);
        }
    }

    private static NoticeKind StoppedNotice(string[] scopes) =>
        CredentialScopes.IsHook(scopes) ? NoticeKind.WebhookStopped
        : CredentialScopes.IsManagement(scopes) ? NoticeKind.ManagementKeyEnded
        : NoticeKind.CredentialStopped;

    // Every stored group key must be one the rotation sealed again; a key added since (by a rotation elsewhere) refuses.
    private static bool Reseal(List<GroupKey> rows, IReadOnlyList<GroupKey> resealed)
    {
        if (rows.Count != resealed.Count)
        {
            return false;
        }

        foreach (var row in rows)
        {
            var match = resealed.SingleOrDefault(r => r.Group == row.Group && r.GroupEpoch == row.GroupEpoch);
            if (match is null || !match.PublicKey.AsSpan().SequenceEqual(row.PublicKey))
            {
                return false;
            }

            row.WrappedPrivateKey = match.WrappedPrivateKey;
        }

        return true;
    }
}
