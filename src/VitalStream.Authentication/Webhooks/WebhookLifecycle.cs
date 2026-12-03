// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>New secret, pause, resume and delete of an existing webhook.</summary>
public sealed class WebhookLifecycle(BoundContextFactory contexts, WebhookIssuer issuer, WebhookGate gate, CredentialRevocation revocation, ManifestAnchors anchors)
{
    /// <summary>
    /// Gives the hook a new secret, and <paramref name="publicKey"/> as its receiver key if there is one, also after a full key change stopped it,
    /// for the same groups or for <paramref name="groups"/>. The same groups are never taken
    /// from the scopes text alone: the rows must pass their tags, and while the keys are current the groups must be ones
    /// its wraps cover.
    /// </summary>
    public async Task<(WebhookOutcome Outcome, IssuedWebhook? Issued)> RotateAsync(
        Guid userId, IWebhookKeySource source, Guid webhookId, byte[]? publicKey, IReadOnlyList<TypeGroup>? groups, CancellationToken cancellationToken)
    {
        Webhook? webhook;
        ApiCredential credential;
        List<TypeGroup> held;
        await using (var context = contexts.For(userId))
        {
            webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
            if (webhook is null)
            {
                return (WebhookOutcome.NotFound, null);
            }

            credential = await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == webhook.CredentialId, cancellationToken);
            held = await GroupsAsync(context, credential, cancellationToken);
        }

        if (!gate.IsAuthentic(webhook, credential) || credential.RevokedAt is not null || credential.PublicKey is null || held.Count == 0)
        {
            return (WebhookOutcome.Tampered, null);
        }

        // An expiry starts again with the same length.
        int? days = credential.ExpiresAt == WebhookPolicy.NoExpiry ? null : (int)Math.Ceiling((credential.ExpiresAt - credential.CreatedAt).TotalDays);
        var sameKey = publicKey is null || publicKey.AsSpan().SequenceEqual(credential.PublicKey);
        var spec = new WebhookSpec(credential.Name, webhook.Url, publicKey ?? credential.PublicKey, groups ?? held, days)
        {
            PublicKeyFrom = sameKey ? credential.PublicKeyFrom : source.IssuedBy,
        };
        return await issuer.IssueAsync(userId, source, spec, webhook, cancellationToken);
    }

    /// <summary>Revokes the key material (anchored outside Postgres first), then removes the hook and its log. Repeat-safe.</summary>
    public async Task<RevokeOutcome> DeleteAsync(Guid userId, Guid sessionId, Guid webhookId, bool asLeaked, CancellationToken cancellationToken)
    {
        Guid? credentialId;
        await using (var context = contexts.For(userId))
        {
            credentialId = await context.Webhooks.Where(h => h.Id == webhookId).Select(h => (Guid?)h.CredentialId).SingleOrDefaultAsync(cancellationToken);
        }

        if (credentialId is not { } id)
        {
            return RevokeOutcome.NotFound;
        }

        // A failed rotation leaves the (revoked) hook listed, so the owner can ask again.
        var outcome = await revocation.RevokeAsync(userId, sessionId, id, asLeaked, cancellationToken);
        if (outcome == RevokeOutcome.Revoked)
        {
            await RemoveAsync(userId, webhookId, id, cancellationToken);
            anchors.ResumeWebhook(userId, webhookId);
        }

        return outcome;
    }

    /// <summary>
    /// The owner pauses the hook (cancelling what was asked for) or lets it deliver again, from where it stopped; false when there is no such hook. The pause
    /// is anchored outside Postgres, so nobody who can only write the database undoes it.
    /// </summary>
    public async Task<bool> SetPausedAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        await using (var context = contexts.For(userId))
        {
            if (!await context.Webhooks.AnyAsync(h => h.Id == webhookId, cancellationToken))
            {
                return false;
            }
        }

        if (paused)
        {
            anchors.PauseWebhook(userId, webhookId);
        }
        else
        {
            anchors.ResumeWebhook(userId, webhookId);
        }

        return await ChangeStateAsync(userId, webhookId, paused, cancellationToken);
    }

    /// <summary>
    /// As <see cref="SetPausedAsync"/>, but through a management key, which does not undo the owner's pause.
    /// </summary>
    public async Task<KeyPauseOutcome> SetPausedByKeyAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        if (!paused && anchors.IsWebhookPaused(userId, webhookId))
        {
            return KeyPauseOutcome.PausedByOwner;
        }

        return await ChangeStateAsync(userId, webhookId, paused, cancellationToken) ? KeyPauseOutcome.Done : KeyPauseOutcome.NotFound;
    }

    private static async Task<List<TypeGroup>> GroupsAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        var groups = CredentialScopes.HookGroups(credential.Scopes).Order().ToList();
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        if (credential.KeyEpoch != epoch)
        {
            return groups;
        }

        var wrapped = await context.KeyWraps.AsNoTracking()
            .Where(w => w.CredentialId == credential.Id && w.Group != null)
            .Select(w => w.Group!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. groups.Intersect(wrapped)];
    }

    private async Task<bool> ChangeStateAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        var state = paused ? WebhookState.Paused : WebhookState.Active;
        await using var context = contexts.For(userId);
        var found = await context.Webhooks.Where(h => h.Id == webhookId).ExecuteUpdateAsync(
            u => u.SetProperty(h => h.State, state)
                .SetProperty(h => h.ConsecutiveFailures, 0)
                .SetProperty(h => h.NextAttemptAt, (DateTimeOffset?)null),
            cancellationToken) > 0;
        if (found && paused)
        {
            await WebhookResults.CancelAsync(context, webhookId, manualOnly: true, cancellationToken);
        }

        return found;
    }

    // Not when a new secret came in between: that hook's key material is live and must be revoked by its own delete.
    private async Task RemoveAsync(Guid userId, Guid webhookId, Guid credentialId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            if (await context.Webhooks.AnyAsync(h => h.Id == webhookId && h.CredentialId == credentialId, cancellationToken))
            {
                await context.WebhookDeliveries.Where(d => d.WebhookId == webhookId).ExecuteDeleteAsync(cancellationToken);
                await context.Webhooks.Where(h => h.Id == webhookId).ExecuteDeleteAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });
    }
}
