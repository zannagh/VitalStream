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
/// (opened from the copy sealed under this session's root key) to the key stored for that epoch. A scope added in the
/// database therefore earns nothing. A credential whose key material does not open is skipped and named in a notice;
/// one bad row never stops the rotation. Revoked credentials hold no access key and get nothing; that is what keeps a
/// credential revoked as leaked away from data uploaded after the rotation.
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

        // Credentials made before a full rotation hold an access key sealed under the previous root key; see the README.
        var holders = await context.ApiCredentials.AsNoTracking()
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now && c.SealedAccessKey != null && c.KeyEpoch == user.KeyEpoch)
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

        var previousKey = await context.GroupKeys.AsNoTracking()
            .Where(g => g.Group == group && g.GroupEpoch == previous)
            .Select(g => g.PublicKey)
            .SingleAsync(cancellationToken);
        if (!vault.TryUse(sessionId, user.Id, keys => keys.AreCurrentFor(user) ? Wrap(keys, holders, previousKey, groupEpoch, groupKey) : null, out var result)
            || result is null)
        {
            return false;
        }

        context.KeyWraps.AddRange(result.Wraps);
        context.Notices.AddRange(result.Skipped.Select(id => NoticeRows.New(user.Id, NoticeKind.CredentialKeyUnusable, now, group, credentialId: id)));
        return true;
    }

    private RewrapResult Wrap(UnlockedKeys keys, List<CredentialHolding> holders, byte[] previousKey, int groupEpoch, Key groupKey)
    {
        var result = new RewrapResult();
        foreach (var (credential, held) in holders)
        {
            if (TryWrap(keys, credential, held, previousKey, groupEpoch, groupKey) is { } wrap)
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
    private KeyWrap? TryWrap(UnlockedKeys keys, ApiCredential credential, KeyWrap held, byte[] previousKey, int groupEpoch, Key groupKey)
    {
        if (!integrity.Verify(credential))
        {
            return null;
        }

        try
        {
            using var access = OpenAccess(keys, credential);
            using var opened = CredentialKeyRows.OpenGroupWrap(access, held);
            return CryptographicOperations.FixedTimeEquals(GroupKeys.PublicKeyBytes(opened), previousKey)
                ? CredentialKeyRows.GroupWrap(access, credential, held.Group!.Value, groupEpoch, groupKey)
                : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // An escrowed key (a webhook made through a management key) counts only with its hash in the checked tag: anyone who
    // holds a group key could otherwise seal an access key of their own choice and be handed the next group key.
    private static CredentialAccessKey OpenAccess(UnlockedKeys keys, ApiCredential credential)
    {
        var slot = CredentialKeyRows.AccessSlot(credential);
        var sealedKey = credential.SealedAccessKey!;
        if (sealedKey.Length != AccessKeyEscrow.SealedSize)
        {
            return CredentialAccessKey.OpenWithRootKey(keys.RootKey, slot, sealedKey);
        }

        return credential.SealedKeyHash is { } hash && CryptographicOperations.FixedTimeEquals(hash, SHA256.HashData(sealedKey))
            ? CredentialAccessKey.OpenEscrowed(keys.RootKey, slot, sealedKey)
            : throw new CryptographicException("The sealed access key is not the one the server stored.");
    }
}
