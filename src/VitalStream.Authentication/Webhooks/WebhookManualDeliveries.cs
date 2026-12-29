// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Queues a test ping, or an earlier delivery's range again under a new delivery id.</summary>
public sealed class WebhookManualDeliveries(BoundContextFactory contexts, WebhookGate gate, ManifestAnchors anchors, TimeProvider time)
{
    public Task<ManualOutcome> PingAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken) =>
        AddAsync(userId, webhookId, null, cancellationToken);

    public Task<ManualOutcome> RedeliverAsync(Guid userId, Guid webhookId, Guid deliveryId, CancellationToken cancellationToken) =>
        AddAsync(userId, webhookId, deliveryId, cancellationToken);

    private async Task<ManualOutcome> AddAsync(Guid userId, Guid webhookId, Guid? again, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await AccountLock.TakeAsync(context, userId, cancellationToken);
            var earlier = again is null ? null : await context.WebhookDeliveries.AsNoTracking()
                .SingleOrDefaultAsync(
                    d => d.Id == again && d.WebhookId == webhookId && d.Status != WebhookDeliveryStatus.Pending && d.Event != WebhookEvent.Resync, cancellationToken);
            var state = await context.Webhooks.Where(h => h.Id == webhookId).Select(h => (WebhookState?)h.State).SingleOrDefaultAsync(cancellationToken);
            if (state is null || (again is not null && earlier is null))
            {
                return ManualOutcome.NotFound;
            }

            // Nothing is queued for a hook whose rows are not to be believed, not even a ping.
            if (await WebhookLifecycle.StandingAsync(context, gate, webhookId, cancellationToken) != KeyStanding.Sound)
            {
                return ManualOutcome.NotActive;
            }

            if (IsHeldBack(userId, webhookId, state.Value, earlier))
            {
                return ManualOutcome.NotActive;
            }

            if (!await WebhookBudget.TryAskAsync(context, userId, time.GetUtcNow(), cancellationToken))
            {
                return ManualOutcome.TooMany;
            }

            context.WebhookDeliveries.Add(new WebhookDelivery
            {
                Id = Guid.NewGuid(), UserId = userId, WebhookId = webhookId, Manual = true, CreatedAt = time.GetUtcNow(),
                Event = earlier?.Event ?? WebhookEvent.Ping, AfterSeq = earlier?.AfterSeq ?? 0, ThroughSeq = earlier?.ThroughSeq ?? 0,
            });
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ManualOutcome.Queued;
        });
    }

    // A stopped hook takes nothing. A ping carries no records, so a paused hook may be tested; an earlier delivery of
    // records is not sent again while the hook is paused.
    private bool IsHeldBack(Guid userId, Guid webhookId, WebhookState state, WebhookDelivery? earlier) =>
        state == WebhookState.Stopped
        || ((state != WebhookState.Active || anchors.IsWebhookPaused(userId, webhookId))
            && earlier is { Event: not WebhookEvent.Ping });
}
