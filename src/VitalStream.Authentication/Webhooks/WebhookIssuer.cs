// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Makes webhooks, from the owner's session or through a management key. The account's phone holds the keys, so a new
/// <see cref="ApiCredential"/> with <c>hook:</c> scopes is made with no keys at all and paused
/// (<see cref="CredentialPause.New"/>) until the phone approves it with a credential grant. The secret only signs; the
/// stored verifier is random, so it authenticates nothing.
/// </summary>
public sealed class WebhookIssuer(
    BoundContextFactory contexts,
    InstanceKeys instance,
    CredentialIntegrity credentials,
    CredentialGuard guard,
    WebhookIntegrity webhooks,
    IOptions<WebhookOptions> options,
    TimeProvider time)
{
    /// <summary>Makes a webhook that waits for the phone's approval.</summary>
    public async Task<(WebhookOutcome Outcome, IssuedWebhook? Issued)> IssueAsync(
        Guid userId,
        PhoneApprovalKeySource source,
        WebhookSpec spec,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(spec);
        if (!options.Value.AllowsPort(new Uri(spec.Url).Port))
        {
            return (WebhookOutcome.PortRefused, null);
        }

        User user;
        await using (var context = contexts.For(userId))
        {
            user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        }

        var credential = NewCredential(user, spec, source);
        var secret = RandomNumberGenerator.GetBytes(WebhookToken.SecretBytes);
        try
        {
            credential.RowMac = credentials.Tag(credential);
            var webhook = NewWebhook(credential, spec, secret);
            var outcome = await SaveAsync(webhook, credential, cancellationToken);
            return outcome == WebhookOutcome.Done
                ? (outcome, new IssuedWebhook(webhook.Id, WebhookToken.Format(credential.Id, secret), credential.ExpiresAt))
                : (outcome, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private ApiCredential NewCredential(User user, WebhookSpec spec, PhoneApprovalKeySource source)
    {
        // Whole milliseconds, as the database and the tag keep it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        return new ApiCredential
        {
            Id = source.CredentialId,
            IssuedBy = source.IssuedBy,
            PublicKeyFrom = source.IssuedBy,
            UserId = user.Id,
            Name = spec.Name,
            PublicKey = spec.PublicKey,
            WebhookId = Guid.NewGuid(),
            Scopes = [.. spec.Groups.Select(g => CredentialScopes.HookPrefix + TypeGroupNames.NameOf(g)).Order(StringComparer.Ordinal)],
            KeyEpoch = user.KeyEpoch,
            CreatedAt = now,
            ExpiresAt = spec.LifetimeDays is { } days ? now.AddDays(days) : WebhookPolicy.NoExpiry,
            Verifier = RandomNumberGenerator.GetBytes(CredentialWraps.VerifierSize),
            PausedAt = now,
            PauseReason = CredentialPause.New,
        };
    }

    private Webhook NewWebhook(ApiCredential credential, WebhookSpec spec, byte[] secret)
    {
        var signing = WebhookSigningKey.Derive(secret, credential.Id);
        try
        {
            var webhook = new Webhook
            {
                Id = credential.WebhookId!.Value,
                UserId = credential.UserId,
                CredentialId = credential.Id,
                Url = spec.Url,
                SealedSigningKey = WebhookSigningKey.Seal(instance.Pepper, credential.UserId, credential.Id, signing),
                CreatedAt = credential.CreatedAt,
                CaughtUpAt = credential.CreatedAt,
                CreatedBy = credential.IssuedBy,
            };
            WebhookLocationEvents.Apply(webhook, spec.LocationEvents, spec.CollectMinutes, newest: 0);
            return webhook;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signing);
        }
    }

    // Takes the account lock, as a key change does, so a key change is either seen here or sees this hook. Repeat-safe:
    // a repeat after a lost commit reply finds the credential by its id.
    private async Task<WebhookOutcome> SaveAsync(Webhook webhook, ApiCredential credential, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await PhoneKeyedEpochAsync(context, credential.UserId, cancellationToken) != credential.KeyEpoch || !guard.IsAnchorReadable)
            {
                return WebhookOutcome.KeysChanged;
            }

            if (await TakenAsync(context, credential, cancellationToken) is { } taken)
            {
                return taken;
            }

            if (credential.IssuedBy is { } manager && !await IsLiveAsync(context, manager, cancellationToken))
            {
                return WebhookOutcome.NoKeys;
            }

            if (!await WebhookBudget.TryIssueAsync(context, credential.UserId, time.GetUtcNow(), cancellationToken))
            {
                return WebhookOutcome.TooOften;
            }

            if (await context.Webhooks.CountAsync(cancellationToken) >= WebhookPolicy.MaxPerAccount)
            {
                return WebhookOutcome.TooMany;
            }

            // Only what changes from now on is delivered; the tag covers where that is.
            webhook.StartSeq = await SampleQueries.NewestChangeAsync(context, cancellationToken);
            webhook.RowMac = webhooks.Tag(webhook);
            (webhook.Cursor, webhook.State) = (webhook.StartSeq, WebhookState.Paused);
            context.ApiCredentials.Add(PhoneCredentialIssuer.Copy(credential));
            context.Webhooks.Add(webhook);
            context.Notices.Add(NoticeRows.New(credential.UserId, NoticeKind.WebhookCreated, time.GetUtcNow(), credentialId: credential.Id));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
            return WebhookOutcome.Done;
        });
    }

    // Ours from an attempt whose reply was lost: the verifier is random per call, so only our own row has it.
    private static async Task<WebhookOutcome?> TakenAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        var stored = await context.ApiCredentials.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == credential.Id).Select(c => c.Verifier).SingleOrDefaultAsync(cancellationToken);
        return stored is null ? null : stored.AsSpan().SequenceEqual(credential.Verifier) ? WebhookOutcome.Done : WebhookOutcome.KeysChanged;
    }

    // Under the account lock: a management key revoked meanwhile makes nothing more.
    private async Task<bool> IsLiveAsync(VitalStreamDbContext context, Guid managementKeyId, CancellationToken cancellationToken)
    {
        var manager = await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == managementKeyId, cancellationToken);
        return manager is not null && guard.IsSound(manager) && manager.ExpiresAt > time.GetUtcNow();
    }

    // The account lock, only while the account is still phone-keyed.
    private static async Task<int?> PhoneKeyedEpochAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken) =>
        await AccountLock.TakeAsync(context, userId, cancellationToken) is { } epoch && await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken)
            ? epoch
            : null;
}
