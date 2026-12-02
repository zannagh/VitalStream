// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// The group keys a presented management key opens: its own wraps and nothing else, so it can hand out a subset of its
/// groups and never more. Each opened key must match the public key stored for its epoch. The new access key is sealed
/// to the escrow key of the (tagged) management key, and the hash of that goes into the new row's tag.
/// </summary>
public sealed class ManagementKeySource : IWebhookKeySource
{
    private readonly ApiCredential manager;
    private readonly byte[] secret;
    private readonly List<KeyWrap> wraps;
    private readonly List<GroupKey> stored;

    private ManagementKeySource(ApiCredential manager, byte[] secret, List<KeyWrap> wraps, List<GroupKey> stored) =>
        (this.manager, this.secret, this.wraps, this.stored) = (manager, secret, wraps, stored);

    public Guid? IssuedBy => manager.Id;

    /// <summary>Loads what an authenticated management key needs; the context is bound to its account.</summary>
    public static async Task<ManagementKeySource> LoadAsync(
        VitalStreamDbContext context, ApiCredential manager, byte[] secret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(manager);
        var granted = CredentialScopes.GrantGroups(manager.Scopes);
        var wraps = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == manager.Id && granted.Contains(w.Group!.Value))
            .ToListAsync(cancellationToken);
        var stored = await context.GroupKeys.AsNoTracking().Where(g => granted.Contains(g.Group)).ToListAsync(cancellationToken);
        return new ManagementKeySource(manager, secret, wraps, stored);
    }

    public List<KeyWrap>? Prepare(ApiCredential credential, byte[] hookSecret, User user, IReadOnlyList<TypeGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(user);
        if (manager.KeyEpoch != user.KeyEpoch || manager.EscrowPublicKey is not { } escrow
            || manager.AccessWrapNonce is null || manager.AccessWrapCiphertext is null
            || groups.Except(CredentialScopes.GrantGroups(manager.Scopes)).Any())
        {
            return null;
        }

        try
        {
            using var held = CredentialAccessKey.OpenWithSecret(
                CredentialKeyRows.AccessHeader(manager), secret, new WrappedKey(null, manager.AccessWrapNonce, manager.AccessWrapCiphertext));
            using var access = CredentialAccessKey.Create();
            var accessWrap = access.WrapWithSecret(CredentialKeyRows.AccessHeader(credential), hookSecret);
            credential.AccessWrapNonce = accessWrap.Nonce;
            credential.AccessWrapCiphertext = accessWrap.Ciphertext;
            credential.SealedAccessKey = access.SealToEscrow(escrow, CredentialKeyRows.AccessSlot(credential));
            credential.SealedKeyHash = SHA256.HashData(credential.SealedAccessKey);
            return [.. stored.Where(g => groups.Contains(g.Group)).Select(g => Rewrap(held, access, credential, g))];
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private KeyWrap Rewrap(CredentialAccessKey held, CredentialAccessKey access, ApiCredential credential, GroupKey epoch)
    {
        var wrap = wraps.SingleOrDefault(w => w.Group == epoch.Group && w.GroupEpoch == epoch.GroupEpoch)
            ?? throw new CryptographicException("The management key does not hold this group key.");
        using var key = CredentialKeyRows.OpenGroupWrap(held, wrap, exportable: true);
        return CryptographicOperations.FixedTimeEquals(GroupKeys.PublicKeyBytes(key), epoch.PublicKey)
            ? CredentialKeyRows.GroupWrap(access, credential, epoch.Group, epoch.GroupEpoch, key)
            : throw new CryptographicException("The group key is not the stored one.");
    }
}
