// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Makes webhooks from an unlocked session, and gives one a new secret. Either way a new <see cref="ApiCredential"/>
/// with <c>hook:</c> scopes is made: a fresh access key wrapped under the new secret and sealed under the root key (so a
/// group rotation can wrap the new group key for it), and wraps of exactly the chosen groups. Its stored verifier is
/// random, so the secret authenticates nothing. A new secret keeps the hook's id, cursor and log; the former key
/// material is revoked through <see cref="CredentialRevocation"/>, which anchors it outside Postgres.
/// </summary>
public sealed class WebhookIssuer(
    BoundContextFactory contexts,
    KeyVault vault,
    InstanceKeys instance,
    CredentialIntegrity credentials,
    WebhookIntegrity webhooks,
    TimeProvider time)
{
    /// <summary>Makes a webhook, or replaces the key material of <paramref name="existing"/>.</summary>
    public async Task<(WebhookOutcome Outcome, IssuedWebhook? Issued)> IssueAsync(
        Guid userId,
        Guid sessionId,
        WebhookSpec spec,
        Webhook? existing,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(spec);
        User user;
        await using (var context = contexts.For(userId))
        {
            user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        }

        var credential = NewCredential(user, spec);
        var secret = RandomNumberGenerator.GetBytes(WebhookToken.SecretBytes);
        try
        {
            if (!vault.TryUse(sessionId, userId, keys => keys.AreCurrentFor(user) ? Prepare(credential, secret, keys, spec.Groups) : null, out var wraps)
                || wraps is null)
            {
                return (WebhookOutcome.NoKeys, null);
            }

            credential.RowMac = credentials.Tag(credential);
            var webhook = NewWebhook(credential, spec, secret, existing);
            var outcome = await SaveAsync(webhook, existing?.CredentialId, credential, wraps, spec.Groups, cancellationToken);
            return outcome == WebhookOutcome.Done
                ? (outcome, new IssuedWebhook(webhook.Id, WebhookToken.Format(credential.Id, secret), credential.ExpiresAt))
                : (outcome, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    // Fills the credential's key material and returns its group wraps. Runs under the vault entry's lock.
    private static List<KeyWrap> Prepare(ApiCredential credential, byte[] secret, UnlockedKeys keys, IReadOnlyList<TypeGroup> groups)
    {
        using var access = CredentialAccessKey.Create();
        var accessWrap = access.WrapWithSecret(CredentialKeyRows.AccessHeader(credential), secret);
        credential.AccessWrapNonce = accessWrap.Nonce;
        credential.AccessWrapCiphertext = accessWrap.Ciphertext;
        credential.SealedAccessKey = access.SealWithRootKey(keys.RootKey, CredentialKeyRows.AccessSlot(credential));
        return [.. keys.AllGroupKeys
            .Where(entry => groups.Contains(entry.Key.Group))
            .Select(entry => CredentialKeyRows.GroupWrap(access, credential, entry.Key.Group, entry.Key.Epoch, entry.Value))];
    }

    private ApiCredential NewCredential(User user, WebhookSpec spec)
    {
        // Whole milliseconds, as the database and the tag keep it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        return new ApiCredential
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Name = spec.Name,
            Scopes = [.. spec.Groups.Select(g => CredentialScopes.HookPrefix + TypeGroupNames.NameOf(g)).Order(StringComparer.Ordinal)],
            KeyEpoch = user.KeyEpoch,
            CreatedAt = now,
            ExpiresAt = spec.LifetimeDays is { } days ? now.AddDays(days) : WebhookPolicy.NoExpiry,
            Verifier = RandomNumberGenerator.GetBytes(CredentialWraps.VerifierSize),
        };
    }

    private Webhook NewWebhook(ApiCredential credential, WebhookSpec spec, byte[] secret, Webhook? existing)
    {
        var signing = WebhookSigningKey.Derive(secret, credential.Id);
        try
        {
            var webhook = new Webhook
            {
                Id = existing?.Id ?? Guid.NewGuid(),
                UserId = credential.UserId,
                CredentialId = credential.Id,
                Url = spec.Url,
                SealedSigningKey = WebhookSigningKey.Seal(instance.Pepper, credential.UserId, credential.Id, signing),
                CreatedAt = existing?.CreatedAt ?? credential.CreatedAt,
            };
            webhook.RowMac = webhooks.Tag(webhook);
            return webhook;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signing);
        }
    }

    // Takes the account lock, as a group rotation does, so a rotation is either seen here or sees this hook. Repeat-safe:
    // a repeat after a lost commit reply finds the credential by its id.
    private async Task<WebhookOutcome> SaveAsync(
        Webhook webhook, Guid? replaced, ApiCredential credential, List<KeyWrap> wraps, IReadOnlyList<TypeGroup> groups, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, credential.UserId, cancellationToken) != credential.KeyEpoch)
            {
                return WebhookOutcome.KeysChanged;
            }

            if (await context.ApiCredentials.AnyAsync(c => c.Id == credential.Id, cancellationToken))
            {
                return WebhookOutcome.Done;
            }

            if (!await CredentialIssuer.CoversAsync(context, wraps, groups, cancellationToken))
            {
                return WebhookOutcome.KeysChanged;
            }

            context.ApiCredentials.Add(CredentialIssuer.Copy(credential));
            context.KeyWraps.AddRange(wraps.Select(CredentialIssuer.Copy));
            context.Notices.Add(NoticeRows.New(credential.UserId, NoticeKind.WebhookCreated, time.GetUtcNow(), credentialId: credential.Id));
            var outcome = await PutAsync(context, webhook, replaced, cancellationToken);
            if (outcome == WebhookOutcome.Done)
            {
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            return outcome;
        });
    }

    private static async Task<WebhookOutcome> PutAsync(VitalStreamDbContext context, Webhook webhook, Guid? replaced, CancellationToken cancellationToken)
    {
        if (replaced is null)
        {
            if (await context.Webhooks.CountAsync(cancellationToken) >= WebhookPolicy.MaxPerAccount)
            {
                return WebhookOutcome.TooMany;
            }

            // Only what changes from now on is delivered.
            context.Webhooks.Add(new Webhook
            {
                Id = webhook.Id, UserId = webhook.UserId, CredentialId = webhook.CredentialId, Url = webhook.Url,
                SealedSigningKey = webhook.SealedSigningKey, CreatedAt = webhook.CreatedAt, RowMac = webhook.RowMac,
                Cursor = await SampleQueries.NewestChangeAsync(context, cancellationToken),
            });
            return WebhookOutcome.Done;
        }

        // Another new secret, or a deletion, may have come first.
        var row = await context.Webhooks.SingleOrDefaultAsync(h => h.Id == webhook.Id && h.CredentialId == replaced, cancellationToken);
        if (row is null)
        {
            return WebhookOutcome.NotFound;
        }

        (row.CredentialId, row.Url, row.SealedSigningKey, row.RowMac) = (webhook.CredentialId, webhook.Url, webhook.SealedSigningKey, webhook.RowMac);
        return WebhookOutcome.Done;
    }
}
