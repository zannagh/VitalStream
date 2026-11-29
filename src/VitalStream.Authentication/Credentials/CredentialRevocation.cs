// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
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
/// read scopes, so a scope removed in the database cannot make a leaked revoke skip a group it held a key of. What it could already read stays readable to a
/// holder of its secret and an older backup (accepted residual). The leaked mark is set only once every rotation is
/// done, so asking again after a failure rotates again.
/// </summary>
public sealed class CredentialRevocation(BoundContextFactory contexts, KeyManifestUpdates manifests, TimeProvider time)
{
    public async Task<RevokeOutcome> RevokeAsync(Guid userId, Guid sessionId, Guid credentialId, bool asLeaked, CancellationToken cancellationToken)
    {
        var (revoked, groups) = await RevokeRowAsync(userId, credentialId, cancellationToken);
        if (revoked is null)
        {
            return RevokeOutcome.NotFound;
        }

        if (!asLeaked || revoked.RevokedForCause)
        {
            return RevokeOutcome.Revoked;
        }

        foreach (var group in groups)
        {
            if (!await manifests.RotateGroupAsync(userId, sessionId, group, cancellationToken))
            {
                return RevokeOutcome.RotationFailed;
            }
        }

        await using var context = contexts.For(userId);
        await context.ApiCredentials.Where(c => c.Id == credentialId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedForCause, true), cancellationToken);
        return RevokeOutcome.Revoked;
    }

    // The credential as it is after revocation and the groups it could read; null when the account has no such
    // credential. Repeat-safe.
    private async Task<(ApiCredential? Credential, IReadOnlyList<TypeGroup> Groups)> RevokeRowAsync(Guid userId, Guid credentialId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync<(ApiCredential?, IReadOnlyList<TypeGroup>)>(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var credential = await context.ApiCredentials.SingleOrDefaultAsync(c => c.Id == credentialId, cancellationToken);
            if (credential is null)
            {
                return (null, []);
            }

            var groups = await ReadableGroupsAsync(context, credential, cancellationToken);
            if (credential.RevokedAt is not null)
            {
                return (credential, groups);
            }

            await context.KeyWraps.Where(w => w.CredentialId == credentialId).ExecuteDeleteAsync(cancellationToken);
            var now = time.GetUtcNow();
            credential.RevokedAt = now;
            credential.AccessWrapNonce = null;
            credential.AccessWrapCiphertext = null;
            credential.SealedAccessKey = null;
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.CredentialRevoked, now, credentialId: credentialId));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (credential, groups);
        });
    }

    // The groups of its wraps (none once revoked), plus its read scopes.
    private static async Task<IReadOnlyList<TypeGroup>> ReadableGroupsAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        var wrapped = await context.KeyWraps
            .Where(w => w.CredentialId == credential.Id && w.Group != null)
            .Select(w => w.Group!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. wrapped.Union(CredentialScopes.ReadGroups(credential.Scopes)).Order()];
    }
}
