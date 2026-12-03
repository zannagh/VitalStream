// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Deletes a webhook. Its id is anchored as deleted first, for good: from then on no key of it is believed, whichever rows
/// are hidden, pointed elsewhere or put back later. Which keys are its own is read from their tags, not from the webhook's
/// row. The owner's pause is kept, so a put-back row stays paused too. Repeat-safe.
/// </summary>
public sealed class WebhookDeletion(BoundContextFactory contexts, WebhookGate gate, CredentialGuard guard, CredentialRevocation revocation, ManifestAnchors anchors)
{
    public async Task<RevokeOutcome> DeleteAsync(Guid userId, Guid sessionId, Guid webhookId, bool asLeaked, CancellationToken cancellationToken)
    {
        await using (var context = contexts.For(userId))
        {
            if (!await context.Webhooks.AnyAsync(h => h.Id == webhookId, cancellationToken))
            {
                return RevokeOutcome.NotFound;
            }
        }

        anchors.DeleteWebhook(userId, webhookId);
        var found = await FindAsync(userId, webhookId, cancellationToken);

        // A failed rotation leaves the (stopped) hook listed, so the owner can ask again.
        var outcome = await revocation.RevokeAllAsync(userId, sessionId, found.Keys, asLeaked, found.EveryGroup, cancellationToken);
        if (outcome != RevokeOutcome.Revoked)
        {
            return outcome;
        }

        // Nothing this server wrote names this id, so its real keys may be elsewhere: never a false success.
        if (!found.IsKnown)
        {
            return RevokeOutcome.Unclear;
        }

        await RemoveAsync(userId, webhookId, cancellationToken);
        return outcome;
    }

    // Under the account lock, so a new secret being made either is seen here or sees the deletion.
    private async Task<DeletedKeys> FindAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            await DamagedRows.MarkAsync(context, userId, cancellationToken);
            var webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
            var pointed = webhook?.CredentialId;
            var keys = await context.ApiCredentials.AsNoTracking().Where(c => c.WebhookId == webhookId || c.Id == pointed).ToListAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Found(webhook, keys);
        });
    }

    private DeletedKeys Found(Webhook? webhook, List<ApiCredential> keys)
    {
        var named = keys.SingleOrDefault(c => c.Id == webhook?.CredentialId);
        var whole = webhook is not null && named is not null && gate.IsAuthentic(webhook, named);
        if (webhook is not null && !whole && named?.WebhookId is { } other && guard.IsAuthentic(named))
        {
            // The owner was shown that key's name and groups, so its webhook ends as well.
            anchors.DeleteWebhook(webhook.UserId, other);
        }

        // Any other key may be an older one, whose rows are genuine but whose groups are not all: then every group counts.
        var current = whole && gate.Check(webhook!, named!, deleting: true) == KeyStanding.Sound;
        var isKnown = webhook is null || gate.IsOwnRow(webhook) || keys.Any(c => c.WebhookId == webhook.Id && guard.IsAuthentic(c));
        return new DeletedKeys([.. keys.Select(c => c.Id)], isKnown, !current);
    }

    private async Task RemoveAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            await context.WebhookDeliveries.Where(d => d.WebhookId == webhookId).ExecuteDeleteAsync(cancellationToken);
            await context.Webhooks.Where(h => h.Id == webhookId).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }
}
