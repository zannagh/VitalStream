// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Deletes a webhook. Its id is anchored as deleted first, for good: from then on no key of it is believed, whichever rows
/// are hidden, pointed elsewhere or put back later. Which keys are its own is read from their tags, not from the webhook's
/// row. The owner's pause is kept, so a put-back row stays paused too. Repeat-safe. A row that nothing this server wrote
/// names is removed too, but the deletion is not reported as done: its real keys may be elsewhere, and a notice says so
/// for as long as the account's notices are kept.
/// </summary>
public sealed class WebhookDeletion(
    BoundContextFactory contexts, WebhookGate gate, CredentialGuard guard, CredentialRevocation revocation, ManifestAnchors anchors, TimeProvider time)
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
        var found = await FindAsync(userId, webhookId, asLeaked, cancellationToken);

        // As leaked, every group: an earlier key of it, whose rows may be hidden, may have had any.
        // A failed rotation leaves the (stopped) hook listed, so the owner can ask again.
        var outcome = await revocation.RevokeAllAsync(userId, sessionId, found.Keys, asLeaked, everyGroup: true, cancellationToken);
        if (outcome != RevokeOutcome.Revoked)
        {
            return outcome;
        }

        // Nothing more can be learned from the row, so it goes either way and does not keep one of the account's places.
        await RemoveAsync(userId, webhookId, found.IsKnown, cancellationToken);

        // Nothing this server wrote names this id, so its real keys may be elsewhere: never a false success.
        return found.IsKnown ? outcome : RevokeOutcome.Unclear;
    }

    // Under the account lock, so a new secret being made either is seen here or sees the deletion.
    private async Task<DeletedKeys> FindAsync(Guid userId, Guid webhookId, bool asLeaked, CancellationToken cancellationToken)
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
            if (!asLeaked && await SparesPointedAsync(context, webhookId, keys.SingleOrDefault(c => c.Id == pointed), keys, cancellationToken))
            {
                keys.RemoveAll(c => c.Id == pointed);
            }

            await transaction.CommitAsync(cancellationToken);
            return Found(webhook, keys);
        });
    }

    // Whether a routine deletion leaves the key the row points at alone: this server wrote it for something else (an API
    // key, or another webhook that is still there), and this webhook has a key of its own. As leaked it ends too, since it
    // is the key the owner was shown.
    private async Task<bool> SparesPointedAsync(
        VitalStreamDbContext context, Guid webhookId, ApiCredential? pointed, List<ApiCredential> keys, CancellationToken cancellationToken)
    {
        if (pointed is null || pointed.WebhookId == webhookId || !guard.IsAuthentic(pointed)
            || !keys.Any(c => c.WebhookId == webhookId && guard.IsAuthentic(c)))
        {
            return false;
        }

        return pointed.WebhookId is not { } other || await context.Webhooks.AnyAsync(h => h.Id == other, cancellationToken);
    }

    // The key the row points at, when this server made it for another webhook.
    private ApiCredential? OtherHooksKey(Webhook? webhook, List<ApiCredential> keys)
    {
        var named = keys.SingleOrDefault(c => c.Id == webhook?.CredentialId);
        return webhook is not null && named?.WebhookId is { } other && other != webhook.Id && guard.IsAuthentic(named) ? named : null;
    }

    private DeletedKeys Found(Webhook? webhook, List<ApiCredential> keys)
    {
        if (OtherHooksKey(webhook, keys) is { WebhookId: { } other })
        {
            // The owner was shown that key's name and groups, so its webhook ends as well.
            anchors.DeleteWebhook(webhook!.UserId, other);
        }

        var isKnown = webhook is null || gate.IsOwnRow(webhook) || keys.Any(c => c.WebhookId == webhook.Id && guard.IsAuthentic(c));
        return new DeletedKeys([.. keys.Select(c => c.Id)], isKnown);
    }

    private async Task RemoveAsync(Guid userId, Guid webhookId, bool isKnown, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            await context.WebhookDeliveries.Where(d => d.WebhookId == webhookId).ExecuteDeleteAsync(cancellationToken);
            var removed = await context.Webhooks.Where(h => h.Id == webhookId).ExecuteDeleteAsync(cancellationToken);
            if (!isKnown && removed > 0)
            {
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.WebhookDeletionUnclear, time.GetUtcNow()));
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });
    }
}
