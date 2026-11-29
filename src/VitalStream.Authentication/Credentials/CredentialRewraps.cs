// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Gives a rotated group's new key to the credentials that may still read the group. Runs inside the rotation's
/// transaction, after the account row is locked, so a credential saved before it is seen and one saved after it
/// already wraps the new epoch (see <see cref="CredentialIssuer"/>). Each access key is opened from its copy under the
/// root key of this session. Revoked credentials hold no access key and get nothing; that is what keeps a credential
/// revoked as leaked away from data uploaded after the rotation.
/// </summary>
public sealed class CredentialRewraps(KeyVault vault, TimeProvider time)
{
    /// <summary>Adds the wraps to <paramref name="context"/>; false when the session's keys are not current.</summary>
    public async Task<bool> AddAsync(
        VitalStreamDbContext context,
        Guid sessionId,
        User user,
        TypeGroup group,
        int groupEpoch,
        Key groupKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        var scope = CredentialScopes.ReadPrefix + TypeGroupNames.NameOf(group);
        var now = time.GetUtcNow();

        // Credentials made before a full rotation hold an access key sealed under the previous root key; see the README.
        var credentials = await context.ApiCredentials.AsNoTracking()
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now && c.SealedAccessKey != null && c.KeyEpoch == user.KeyEpoch && c.Scopes.Contains(scope))
            .ToListAsync(cancellationToken);
        if (credentials.Count == 0)
        {
            return true;
        }

        if (!vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user) ? Wrap(keys, credentials, group, groupEpoch, groupKey) : null, out var wraps)
            || wraps is null)
        {
            return false;
        }

        context.KeyWraps.AddRange(wraps);
        return true;
    }

    private static List<KeyWrap> Wrap(UnlockedKeys keys, List<ApiCredential> credentials, TypeGroup group, int groupEpoch, Key groupKey)
    {
        var wraps = new List<KeyWrap>(credentials.Count);
        foreach (var credential in credentials)
        {
            using var access = CredentialAccessKey.OpenWithRootKey(keys.RootKey, CredentialKeyRows.AccessSlot(credential), credential.SealedAccessKey!);
            wraps.Add(CredentialKeyRows.GroupWrap(access, credential, group, groupEpoch, groupKey));
        }

        return wraps;
    }
}
