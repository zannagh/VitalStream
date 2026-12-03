// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Webhooks;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Makes API credentials from an unlocked session: a random id and 256-bit secret, the verifier, a new access key
/// wrapped under the secret's KEK and sealed under the root key, and a wrap of every epoch of each granted group's key
/// (older epochs too, for data sealed before a rotation) under the access key. Other groups' keys, the root key and the
/// identity key are never wrapped for it. The save takes the account lock and checks that the wrapped epochs are still
/// all there are, so a group rotation that committed meanwhile is never missed (it would otherwise leave the credential
/// unable to read later uploads); the caller then simply asks again. A credential that may write is also recorded in
/// <see cref="WriteGrants"/>, outside Postgres, before its row commits.
/// </summary>
public sealed class CredentialIssuer(BoundContextFactory contexts, KeyVault vault, CredentialIntegrity integrity, CredentialGuard guard, WriteGrants grants, TimeProvider time)
{
    public Task<(CreateOutcome Outcome, IssuedCredential? Issued)> CreateAsync(
        Guid userId, Guid sessionId, string name, string[] scopes, int lifetimeDays, CancellationToken cancellationToken) =>
        IssueAsync(userId, sessionId, name, scopes, publicKey: null, TimeSpan.FromDays(lifetimeDays), cancellationToken);

    /// <summary>Makes a management key; its group keys are sealed to the agent's public key, so the server cannot open them.</summary>
    public Task<(CreateOutcome Outcome, IssuedCredential? Issued)> CreateManagementAsync(
        Guid userId, Guid sessionId, string name, string[] scopes, byte[] publicKey, TimeSpan lifetime, CancellationToken cancellationToken) =>
        IssueAsync(userId, sessionId, name, scopes, publicKey, lifetime, cancellationToken);

    /// <summary>Whether the stored epochs of <paramref name="groups"/> are exactly the wrapped ones; call with the account locked.</summary>
    internal static async Task<bool> CoversAsync(VitalStreamDbContext context, List<KeyWrap> wraps, IReadOnlyList<TypeGroup> groups, CancellationToken cancellationToken)
    {
        var stored = await context.GroupKeys.AsNoTracking()
            .Where(g => groups.Contains(g.Group))
            .Select(g => new { g.Group, g.GroupEpoch })
            .ToListAsync(cancellationToken);
        var wrapped = wraps.Select(w => new { Group = w.Group!.Value, GroupEpoch = w.GroupEpoch!.Value }).ToHashSet();
        return stored.Count == wrapped.Count && stored.All(wrapped.Contains);
    }

    // A fresh entity per attempt, so a retried attempt never sees rows a failed one was tracking.
    internal static ApiCredential Copy(ApiCredential c) => new()
    {
        Id = c.Id, UserId = c.UserId, Name = c.Name, Verifier = c.Verifier, Scopes = c.Scopes, KeyEpoch = c.KeyEpoch,
        AccessWrapNonce = c.AccessWrapNonce, AccessWrapCiphertext = c.AccessWrapCiphertext, SealedAccessKey = c.SealedAccessKey,
        CreatedAt = c.CreatedAt, ExpiresAt = c.ExpiresAt, RowMac = c.RowMac, PublicKey = c.PublicKey, IssuedBy = c.IssuedBy, PublicKeyFrom = c.PublicKeyFrom,
        WebhookId = c.WebhookId,
    };

    internal static KeyWrap Copy(KeyWrap w) => new()
    {
        Id = w.Id, UserId = w.UserId, Kind = w.Kind, Group = w.Group, GroupEpoch = w.GroupEpoch, CredentialId = w.CredentialId,
        KeyEpoch = w.KeyEpoch, Kdf = w.Kdf, Nonce = w.Nonce, Ciphertext = w.Ciphertext,
    };

    private async Task<(CreateOutcome Outcome, IssuedCredential? Issued)> IssueAsync(
        Guid userId,
        Guid sessionId,
        string name,
        string[] scopes,
        byte[]? publicKey,
        TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        User user;
        await using (var context = contexts.For(userId))
        {
            user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        }

        // Whole milliseconds, as the tag keeps it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            Scopes = scopes,
            KeyEpoch = user.KeyEpoch,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
            PublicKey = publicKey,
            Verifier = [],
        };
        var secret = RandomNumberGenerator.GetBytes(ApiCredentialToken.SecretBytes);
        try
        {
            var groups = CredentialScopes.AllGroups(scopes);
            if (!vault.TryUse(sessionId, userId, keys => keys.AreCurrentFor(user) ? Prepare(credential, secret, keys, groups) : null, out var wraps)
                || wraps is null)
            {
                return (CreateOutcome.NoKeys, null);
            }

            credential.RowMac = integrity.Tag(credential);
            if (!await SaveAsync(credential, wraps, groups, cancellationToken))
            {
                return (CreateOutcome.KeysChanged, null);
            }

            return (CreateOutcome.Created, new IssuedCredential(
                credential.Id,
                CredentialScopes.IsManagement(scopes) ? ManagementToken.Format(credential.Id, secret) : ApiCredentialToken.Format(credential.Id, secret),
                credential.ExpiresAt));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    // Fills the credential's key material and returns its group wraps. Runs under the vault entry's lock.
    private static List<KeyWrap> Prepare(ApiCredential credential, byte[] secret, UnlockedKeys keys, IReadOnlyList<TypeGroup> groups)
    {
        credential.Verifier = CredentialWraps.ComputeVerifier(secret, credential.Id);
        if (credential.PublicKey is not null)
        {
            return [.. keys.AllGroupKeys
                .Where(entry => groups.Contains(entry.Key.Group))
                .Select(entry => CredentialKeyRows.ReceiverWrap(credential, entry.Key.Group, entry.Key.Epoch, entry.Value))];
        }

        using var access = CredentialAccessKey.Create();
        var accessWrap = access.WrapWithSecret(CredentialKeyRows.AccessHeader(credential), secret);
        credential.AccessWrapNonce = accessWrap.Nonce;
        credential.AccessWrapCiphertext = accessWrap.Ciphertext;
        credential.SealedAccessKey = access.SealWithRootKey(keys.RootKey, CredentialKeyRows.AccessSlot(credential));
        return [.. keys.AllGroupKeys
            .Where(entry => groups.Contains(entry.Key.Group))
            .Select(entry => CredentialKeyRows.GroupWrap(access, credential, entry.Key.Group, entry.Key.Epoch, entry.Value))];
    }

    // False when the key epoch or the granted groups' epochs changed since the keys were read. Repeat-safe: a repeat
    // after a lost commit reply finds the credential by its id.
    private async Task<bool> SaveAsync(ApiCredential credential, List<KeyWrap> wraps, IReadOnlyList<TypeGroup> groups, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, credential.UserId, cancellationToken) != credential.KeyEpoch || !guard.IsAnchorReadable)
            {
                return false;
            }

            if (await context.ApiCredentials.AnyAsync(c => c.Id == credential.Id, cancellationToken))
            {
                return true;
            }

            if (!await CoversAsync(context, wraps, groups, cancellationToken))
            {
                return false;
            }

            // Recorded outside Postgres before the commit; a credential with no write scope is never recorded.
            if (CredentialScopes.WritableTypes(credential.Scopes).Count > 0)
            {
                grants.Grant(credential.Id, credential.UserId);
            }

            context.ApiCredentials.Add(Copy(credential));
            context.KeyWraps.AddRange(wraps.Select(Copy));
            context.Notices.Add(NoticeRows.New(credential.UserId, CredentialScopes.IsManagement(credential.Scopes) ? NoticeKind.ManagementKeyCreated : NoticeKind.CredentialCreated, time.GetUtcNow(), credentialId: credential.Id));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
