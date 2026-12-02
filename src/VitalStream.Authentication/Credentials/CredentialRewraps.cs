// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Seals a rotated group's new key to the receivers that could read the group until now. Runs inside the rotation's
/// transaction, after the account row is locked, so a credential saved before it is seen and one saved after it already
/// has the new epoch. A credential qualifies if it holds a wrap of the previous epoch, its row's integrity tag holds and
/// the group is among its tagged scopes, so a scope or public key changed in the database earns nothing. One that fails is
/// skipped and named in a notice; one bad row never stops the rotation. Revoked credentials get nothing; that is what keeps
/// one revoked as leaked away from data uploaded after the rotation.
/// </summary>
public sealed class CredentialRewraps(KeyVault vault, CredentialIntegrity integrity, TimeProvider time)
{
    /// <summary>Adds the wraps (and notices for skipped credentials) to <paramref name="context"/>; false when the session's keys are not current.</summary>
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
        var now = time.GetUtcNow();
        var previous = groupEpoch - 1;

        // Credentials of an earlier key epoch were stopped by a full rotation.
        var holders = await context.ApiCredentials.AsNoTracking()
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now && c.PublicKey != null && c.KeyEpoch == user.KeyEpoch)
            .Join(
                context.KeyWraps.AsNoTracking().Where(w => w.Kind == KeyWrapKind.Credential && w.Group == group && w.GroupEpoch == previous),
                c => c.Id,
                w => w.CredentialId,
                (c, w) => new CredentialHolding(c, w))
            .ToListAsync(cancellationToken);
        if (holders.Count == 0)
        {
            return true;
        }

        if (!vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user), out var current) || !current)
        {
            return false;
        }

        var result = Wrap(holders, groupEpoch, groupKey);
        context.KeyWraps.AddRange(result.Wraps);
        context.Notices.AddRange(result.Skipped.Select(id => NoticeRows.New(user.Id, NoticeKind.CredentialKeyUnusable, now, group, credentialId: id)));
        return true;
    }

    private RewrapResult Wrap(List<CredentialHolding> holders, int groupEpoch, Key groupKey)
    {
        var result = new RewrapResult();
        foreach (var (credential, held) in holders)
        {
            if (TryWrap(credential, held.Group!.Value, groupEpoch, groupKey) is { } wrap)
            {
                result.Wraps.Add(wrap);
            }
            else
            {
                result.Skipped.Add(credential.Id);
            }
        }

        return result;
    }

    // Null when the row is not authentic or the group is not in its scopes; the tag covers those and the public key.
    private KeyWrap? TryWrap(ApiCredential credential, TypeGroup group, int groupEpoch, Key groupKey)
    {
        if (!integrity.Verify(credential) || !CredentialScopes.AllGroups(credential.Scopes).Contains(group))
        {
            return null;
        }

        try
        {
            return CredentialKeyRows.ReceiverWrap(credential, group, groupEpoch, groupKey);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
