// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// What a presented secret can open: its access key, then the group keys wrapped for the credential. A group counts as
/// readable only when the wrap of its newest epoch opens and the opened key matches the public key stored for that
/// epoch, and its read scope is still there: a scope alone, or a row a database writer added, grants nothing. Keys
/// are disposed before returning.
/// </summary>
public sealed class CredentialKeyring(BoundContextFactory contexts)
{
    /// <summary>The groups whose current key the credential holds, sorted by name.</summary>
    public async Task<IReadOnlyList<string>> ReadableGroupsAsync(ApiCredential credential, byte[] secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.AccessWrapNonce is null || credential.AccessWrapCiphertext is null)
        {
            return [];
        }

        await using var context = contexts.For(credential.UserId);
        var wraps = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credential.Id)
            .ToListAsync(cancellationToken);
        var granted = CredentialScopes.ReadGroups(credential.Scopes);
        var newest = (await context.GroupKeys.AsNoTracking().Where(g => granted.Contains(g.Group)).ToListAsync(cancellationToken))
            .GroupBy(g => g.Group)
            .Select(g => g.MaxBy(k => k.GroupEpoch)!)
            .ToList();
        try
        {
            using var access = CredentialAccessKey.OpenWithSecret(
                CredentialKeyRows.AccessHeader(credential),
                secret,
                new WrappedKey(null, credential.AccessWrapNonce, credential.AccessWrapCiphertext));
            return [.. newest
                .Where(g => Opens(access, wraps.FirstOrDefault(w => w.Group == g.Group && w.GroupEpoch == g.GroupEpoch), g))
                .Select(g => TypeGroupNames.NameOf(g.Group))
                .Order(StringComparer.Ordinal)];
        }
        catch (CryptographicException)
        {
            return [];
        }
    }

    private static bool Opens(CredentialAccessKey access, KeyWrap? wrap, GroupKey stored)
    {
        if (wrap is null)
        {
            return false;
        }

        try
        {
            using var key = CredentialKeyRows.OpenGroupWrap(access, wrap);
            return CryptographicOperations.FixedTimeEquals(GroupKeys.PublicKeyBytes(key), stored.PublicKey);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
