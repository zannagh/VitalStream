// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Gives a rotated group's new key to the credentials that could read the group until now. Runs inside the rotation's
/// transaction, after the account row is locked, so a credential saved before it is seen and one saved after it
/// already wraps the new epoch (see <see cref="CredentialIssuer"/>). A credential qualifies only by what it holds, never
/// by its scopes text: its row's integrity tag holds, and its wrap of the previous epoch opens under its access key
/// (opened from the copy sealed under this session's root key) to the key stored for that epoch; a receiver's group must be in
/// its tagged scopes. A scope added in the
/// database therefore earns nothing. A credential whose key material does not open is skipped and named in a notice;
/// one bad row never stops the rotation. Revoked credentials hold no access key and get nothing; that is what keeps a
/// credential revoked as leaked away from data uploaded after the rotation.
/// </summary>
public sealed class CredentialRewraps(KeyVault vault, CredentialGuard guard, TimeProvider time)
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

        await DamagedRows.MarkAsync(context, user.Id, cancellationToken);

        // Credentials made before a full rotation hold an access key sealed under the previous root key; see the README.
        var (live, unreadable) = await ReadableCredentials.LoadAsync(
            context.ApiCredentials.Where(c => c.RevokedAt == null && c.ExpiresAt > now && (c.SealedAccessKey != null || c.PublicKey != null) && c.KeyEpoch == user.KeyEpoch),
            cancellationToken);
        context.Notices.AddRange(unreadable.Select(id => NoticeRows.New(user.Id, NoticeKind.CredentialKeyUnusable, now, group, credentialId: id)));
        var held = (await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.Group == group && w.GroupEpoch == previous)
            .ToListAsync(cancellationToken)).ToLookup(w => w.CredentialId);

        // A stored wrap proves nothing by itself: anyone who writes the database can plant one. It only makes a credential
        // worth a look (and a notice); a receiver's tagged scopes, or a wrap that opens to the previous key, decide.
        var holders = live
            .Where(c => held.Contains(c.Id) || (c.PublicKey is not null && CredentialScopes.AllGroups(c.Scopes).Contains(group)))
            .Select(c => new CredentialHolding(c, held[c.Id].FirstOrDefault()))
            .ToList();
        if (holders.Count == 0)
        {
            return true;
        }

        var previousKey = await context.GroupKeys.AsNoTracking()
            .Where(g => g.Group == group && g.GroupEpoch == previous)
            .Select(g => g.PublicKey)
            .SingleOrDefaultAsync(cancellationToken);
        if (!vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user) ? Wrap(keys, holders, group, previousKey, groupEpoch, groupKey) : null, out var result)
            || result is null)
        {
            return false;
        }

        context.KeyWraps.AddRange(result.Wraps);
        context.Notices.AddRange(result.Skipped.Select(id => NoticeRows.New(user.Id, NoticeKind.CredentialKeyUnusable, now, group, credentialId: id)));
        return true;
    }

    private RewrapResult Wrap(UnlockedKeys keys, List<CredentialHolding> holders, TypeGroup group, byte[]? previousKey, int groupEpoch, Key groupKey)
    {
        var result = new RewrapResult();
        foreach (var (credential, held) in holders)
        {
            if (TryWrap(keys, credential, held, group, previousKey, groupEpoch, groupKey) is { } wrap)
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

    // Null when the row is not authentic or its key material does not open to the previous epoch's key.
    private KeyWrap? TryWrap(UnlockedKeys keys, ApiCredential credential, KeyWrap? held, TypeGroup group, byte[]? previousKey, int groupEpoch, Key groupKey)
    {
        // Nothing is handed out while the anchor is lost: what it knew of revocations is gone. A row put back after its
        // revocation is authentic, so only the anchor tells it apart.
        if (!guard.IsSound(credential))
        {
            return null;
        }

        // Sealed to a receiver: the tag says which groups and which public key, and nothing else is needed.
        if (credential.PublicKey is not null)
        {
            return CredentialScopes.AllGroups(credential.Scopes).Contains(group)
                ? CredentialKeyRows.ReceiverWrap(credential, group, groupEpoch, groupKey)
                : null;
        }

        if (held is null || previousKey is null)
        {
            return null;
        }

        try
        {
            using var access = CredentialAccessKey.OpenWithRootKey(keys.RootKey, CredentialKeyRows.AccessSlot(credential), credential.SealedAccessKey!);
            using var opened = CredentialKeyRows.OpenGroupWrap(access, held);
            return CryptographicOperations.FixedTimeEquals(GroupKeys.PublicKeyBytes(opened), previousKey)
                ? CredentialKeyRows.GroupWrap(access, credential, group, groupEpoch, groupKey)
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
