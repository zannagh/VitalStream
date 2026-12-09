// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Webhooks;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Revokes a credential: it is refused from then on, and its access key (both copies) and every group wrap are deleted,
/// so its secret opens nothing in a later backup either. This takes the account lock, which a group rotation holds while
/// it wraps the new key for the remaining credentials, so a rotation never wraps for a credential revoked meanwhile.
/// Revoking as leaked then rotates every group it could read (<see cref="KeyManifestUpdates.RotateGroupAsync"/>): data
/// uploaded afterwards is sealed to keys it never had, and the remaining credentials of those groups get the new keys.
/// Which groups it could read is taken from the group wraps it held (read before they are deleted), together with its
/// read scopes when the row's integrity tag holds; when the tag does not hold, every group is rotated. A scope removed
/// in the database therefore cannot make a leaked revoke skip a group. What it could already read stays readable to a
/// holder of its secret and an older backup (accepted residual). The leaked mark is set only once every rotation is
/// done, and is never a reason to skip: every leaked revoke rotates the groups again, so a mark set by a database
/// writer cannot turn the owner's leaked revoke into a no-op (the database also allows the mark only on a revoked row).
/// Its entry in <see cref="WriteGrants"/> is removed first, before the row is looked up, so it can never write again,
/// even if its row is hidden during the revoke or put back in the database later.
/// </summary>
public sealed class CredentialRevocation(
    BoundContextFactory contexts,
    KeyManifestUpdates manifests,
    CredentialIntegrity integrity,
    ManifestAnchors anchors,
    WriteGrants grants,
    TimeProvider time)
{
    public Task<RevokeOutcome> RevokeAsync(Guid userId, Guid sessionId, Guid credentialId, bool asLeaked, CancellationToken cancellationToken) =>
        RevokeAllAsync(userId, sessionId, [credentialId], asLeaked, everyGroup: false, cancellationToken);

    /// <summary>Revokes all of them; as leaked, each group any of them could read is rotated once, or every group there is (always for a webhook's or a management key).</summary>
    public async Task<RevokeOutcome> RevokeAllAsync(
        Guid userId, Guid sessionId, IReadOnlyList<Guid> credentialIds, bool asLeaked, bool everyGroup, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credentialIds);
        var ended = new List<ApiCredential>();
        var readable = new SortedSet<TypeGroup>();
        foreach (var credentialId in credentialIds)
        {
            // Outside Postgres and before the row is even looked up: a row hidden in the database during the revoke must
            // not keep its write grant, nor one put back later.
            grants.Withdraw(credentialId, userId);
            var (revoked, groups) = await RevokeRowAsync(userId, credentialId, cancellationToken);
            readable.UnionWith(groups);
            if (revoked is not null)
            {
                ended.Add(revoked);
            }
        }

        if (ended.Count == 0)
        {
            return RevokeOutcome.NotFound;
        }

        // Never skipped on the stored leaked mark: a repeat rotates again, which costs a new group epoch and is safe.
        if (!asLeaked)
        {
            foreach (var manager in ended.Where(c => CredentialScopes.IsManagement(c.Scopes)))
            {
                await RevokeUnapprovedAsync(userId, manager.Id, cancellationToken);
            }

            return RevokeOutcome.Revoked;
        }

        // Outside Postgres and before its webhooks are looked up. Also for a row that fails its tag, whose scopes say nothing.
        foreach (var credential in ended.Where(c => CredentialScopes.IsManagement(c.Scopes) || !integrity.Verify(c)))
        {
            anchors.MarkManagementKeyLeaked(userId, credential.Id);
        }

        foreach (var credential in ended)
        {
            readable.UnionWith(await RevokeIssuedAsync(userId, credential.Id, cancellationToken));
        }

        await using var context = contexts.For(userId);

        // A webhook's key, or a management key: an earlier key, or a webhook it made, whose rows may be hidden, may have had any group.
        if (everyGroup || ended.Exists(c => CredentialScopes.IsHook(c.Scopes) || CredentialScopes.IsManagement(c.Scopes)))
        {
            readable.UnionWith(await context.GroupKeys.Select(g => g.Group).Distinct().ToListAsync(cancellationToken));
        }

        foreach (var group in readable)
        {
            if (!await manifests.RotateGroupAsync(userId, sessionId, group, cancellationToken))
            {
                return RevokeOutcome.RotationFailed;
            }
        }

        await context.ApiCredentials.Where(c => credentialIds.Contains(c.Id))
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedForCause, true), cancellationToken);
        return RevokeOutcome.Revoked;
    }

    /// <summary>
    /// A management key revoked or run out: the webhooks it made that the phone never approved end with it, and leave the
    /// phone's list. Those approved keep sending.
    /// </summary>
    public async Task RevokeUnapprovedAsync(Guid userId, Guid managementKeyId, CancellationToken cancellationToken)
    {
        List<Guid> unapproved;
        await using (var context = contexts.For(userId))
        {
            var made = context.Webhooks.Where(h => h.CreatedBy == managementKeyId).Select(h => h.CredentialId);
            unapproved = await context.ApiCredentials
                .Where(c => c.RevokedAt == null && c.PauseReason == CredentialPause.New && made.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);
        }

        foreach (var id in unapproved)
        {
            await RevokeRowAsync(userId, id, cancellationToken);
        }

        await StopHooksAsync(userId, unapproved, cancellationToken);
    }

    /// <summary>
    /// On a phone-keyed account, a management key that leaked: it and every webhook it made, approved or not, end in one
    /// step. No group is rotated: the key never held one, and changing the keys is the phone's.
    /// <see cref="RevokeOutcome.PhoneKeys"/> for any other credential, whose leak would need the groups rotated.
    /// </summary>
    public async Task<RevokeOutcome> RevokeLeakedManagerAsync(Guid userId, Guid credentialId, CancellationToken cancellationToken)
    {
        await using (var context = contexts.For(userId))
        {
            var scopes = await context.ApiCredentials.Where(c => c.Id == credentialId).Select(c => c.Scopes).SingleOrDefaultAsync(cancellationToken);
            if (scopes is null)
            {
                return RevokeOutcome.NotFound;
            }

            if (!CredentialScopes.IsManagement(scopes))
            {
                return RevokeOutcome.PhoneKeys;
            }
        }

        if ((await RevokeRowAsync(userId, credentialId, cancellationToken)).Credential is null)
        {
            return RevokeOutcome.NotFound;
        }

        anchors.MarkManagementKeyLeaked(userId, credentialId);
        List<Guid> made;
        await using (var context = contexts.For(userId))
        {
            made = await context.Webhooks.Where(h => h.CreatedBy == credentialId).Select(h => h.CredentialId).ToListAsync(cancellationToken);
        }

        await RevokeIssuedAsync(userId, credentialId, cancellationToken);
        await StopHooksAsync(userId, made, cancellationToken);
        await using var done = contexts.For(userId);
        await done.ApiCredentials.Where(c => c.Id == credentialId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedForCause, true), cancellationToken);
        return RevokeOutcome.Revoked;
    }

    // The webhooks of these keys stop for good; their waiting deliveries go.
    private async Task StopHooksAsync(Guid userId, List<Guid> credentialIds, CancellationToken cancellationToken)
    {
        if (credentialIds.Count == 0)
        {
            return;
        }

        await using var context = contexts.For(userId);
        var hooks = context.Webhooks.Where(h => credentialIds.Contains(h.CredentialId));
        await context.WebhookDeliveries.Where(d => hooks.Any(h => h.Id == d.WebhookId) && d.Status == WebhookDeliveryStatus.Pending)
            .ExecuteDeleteAsync(cancellationToken);
        await hooks.ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Stopped), cancellationToken);
    }

    // The webhooks a leaked management key made, or gave their secret or public key: revoked before the groups rotate, so none of them
    // gets a new key. The key itself is revoked already, and making a hook checks that under the account lock, so none
    // can be added in between. Returns the groups they had.
    private async Task<IReadOnlyList<TypeGroup>> RevokeIssuedAsync(Guid userId, Guid managementKeyId, CancellationToken cancellationToken)
    {
        List<Guid> issued;
        await using (var context = contexts.For(userId))
        {
            var made = context.Webhooks.Where(h => h.CreatedBy == managementKeyId).Select(h => h.CredentialId);
            issued = await context.ApiCredentials
                .Where(c => c.IssuedBy == managementKeyId || c.PublicKeyFrom == managementKeyId || made.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);
        }

        var groups = new HashSet<TypeGroup>();
        foreach (var id in issued)
        {
            groups.UnionWith((await RevokeRowAsync(userId, id, cancellationToken)).Groups);
        }

        return [.. groups];
    }

    // The credential as it is after revocation and the groups it could read; null when the account has no such
    // credential. Repeat-safe. Wraps are deleted even for a row already marked revoked, so a row a database writer
    // marked revoked while leaving its wraps in place is cleaned up, and its groups are still counted. A row whose tag
    // did not hold before keeps a failing tag, so a later leaked revoke still rotates every group.
    private async Task<(ApiCredential? Credential, IReadOnlyList<TypeGroup> Groups)> RevokeRowAsync(Guid userId, Guid credentialId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync<(ApiCredential?, IReadOnlyList<TypeGroup>)>(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            await DamagedRows.MarkAsync(context, userId, cancellationToken);
            var credential = await context.ApiCredentials.SingleOrDefaultAsync(c => c.Id == credentialId, cancellationToken);
            if (credential is null)
            {
                return (null, []);
            }

            var groups = await ReadableGroupsAsync(context, credential, cancellationToken);

            // Outside Postgres and before the row changes: if this write fails nothing is revoked and the owner asks
            // again; if the commit fails after it, the credential stays refused and a repeat finishes the revoke.
            // The expiry of a row that fails its tag is not trusted (a database writer may have set it in the past so the
            // entry would be forgotten at once): such a row is anchored for good, since it may have been a webhook, which can live for good.
            var now = time.GetUtcNow();
            var anchoredUntil = integrity.Verify(credential) && !CredentialScopes.IsHook(credential.Scopes) ? credential.ExpiresAt : WebhookPolicy.NoExpiry;
            anchors.RevokeCredential(userId, credentialId, anchoredUntil, now);
            await context.KeyWraps.Where(w => w.CredentialId == credentialId).ExecuteDeleteAsync(cancellationToken);
            await context.CredentialGrants.Where(g => g.CredentialId == credentialId).ExecuteDeleteAsync(cancellationToken);
            if (credential.RevokedAt is not null)
            {
                await transaction.CommitAsync(cancellationToken);
                return (credential, groups);
            }

            var authentic = integrity.Verify(credential);
            credential.RevokedAt = now;
            credential.RowMac = authentic ? integrity.Tag(credential) : null;
            context.Notices.Add(NoticeRows.New(userId, RevokedNotice(credential.Scopes), now, credentialId: credentialId));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (credential, groups);
        });
    }

    private static NoticeKind RevokedNotice(string[] scopes) =>
        CredentialScopes.IsHook(scopes) ? NoticeKind.WebhookRevoked
        : CredentialScopes.IsManagement(scopes) ? NoticeKind.ManagementKeyEnded
        : NoticeKind.CredentialRevoked;

    // The groups of its wraps, plus its read scopes if the row is authentic; every group that has a key otherwise.
    private async Task<IReadOnlyList<TypeGroup>> ReadableGroupsAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        if (!integrity.Verify(credential))
        {
            return await context.GroupKeys.Select(g => g.Group).Distinct().OrderBy(g => g).ToListAsync(cancellationToken);
        }

        var wrapped = await context.KeyWraps
            .Where(w => w.CredentialId == credential.Id && w.Group != null)
            .Select(w => w.Group!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. wrapped.Union(CredentialScopes.AllGroups(credential.Scopes)).Order()];
    }
}
