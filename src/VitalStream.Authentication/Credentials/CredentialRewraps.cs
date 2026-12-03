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
/// has the new epoch. A credential qualifies if its row's integrity tag holds, the group is among its tagged scopes, and
/// the anchor outside Postgres lists neither it nor the management key behind it as revoked or leaked; stored wraps prove
/// nothing. One that fails is skipped and named in a notice; one bad row never stops the rotation.
/// </summary>
public sealed class CredentialRewraps(KeyVault vault, CredentialIntegrity integrity, ManifestAnchors anchors, TimeProvider time)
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
        var live = await context.ApiCredentials.AsNoTracking()
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now && c.PublicKey != null && c.KeyEpoch == user.KeyEpoch)
            .ToListAsync(cancellationToken);
        var held = (await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.Group == group && w.GroupEpoch == previous && w.CredentialId != null)
            .Select(w => w.CredentialId!.Value)
            .ToListAsync(cancellationToken)).ToHashSet();

        // A stored wrap proves nothing by itself: anyone who writes the database can plant one. It only makes a credential
        // worth a look (and a notice); the tagged scopes decide.
        var holders = live.Where(c => held.Contains(c.Id) || CredentialScopes.AllGroups(c.Scopes).Contains(group)).ToList();
        if (holders.Count == 0)
        {
            return true;
        }

        if (!vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user), out var current) || !current)
        {
            return false;
        }

        var result = Wrap(holders, group, groupEpoch, groupKey);
        context.KeyWraps.AddRange(result.Wraps);
        context.Notices.AddRange(result.Skipped.Select(id => NoticeRows.New(user.Id, NoticeKind.CredentialKeyUnusable, now, group, credentialId: id)));
        return true;
    }

    private RewrapResult Wrap(List<ApiCredential> holders, TypeGroup group, int groupEpoch, Key groupKey)
    {
        var result = new RewrapResult();
        foreach (var credential in holders)
        {
            if (TryWrap(credential, group, groupEpoch, groupKey) is { } wrap)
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

    private KeyWrap? TryWrap(ApiCredential credential, TypeGroup group, int groupEpoch, Key groupKey)
    {
        // Nothing is handed out while the anchor is lost: what it knew of revocations is gone. A row put back after its
        // revocation is authentic, so only the anchor tells it apart.
        if (anchors.IsLost || anchors.IsCredentialRevoked(credential.UserId, credential.Id)
            || anchors.IsManagementKeyLeaked(credential.UserId, credential.IssuedBy, credential.PublicKeyFrom)
            || !integrity.Verify(credential) || !CredentialScopes.AllGroups(credential.Scopes).Contains(group))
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
