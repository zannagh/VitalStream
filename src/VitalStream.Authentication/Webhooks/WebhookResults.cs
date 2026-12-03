// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Writes down how an attempt went, and moves the hook on, makes it wait, or pauses it with a notice.</summary>
public sealed class WebhookResults(BoundContextFactory contexts, TimeProvider time)
{
    public async Task RecordAsync(Webhook webhook, WebhookDelivery delivery, WebhookSendResult result, long bytes, TimeSpan duration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(result);
        await using var outer = contexts.For(webhook.UserId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(webhook.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            // The hook row first (and locked), as pausing and deleting do. Counting the attempt is conditional, so a
            // repeat after a lost commit reply changes nothing.
            var stored = await context.Webhooks.FromSql($"SELECT * FROM webhooks WHERE id = {webhook.Id} FOR UPDATE").SingleOrDefaultAsync(cancellationToken);
            var row = await context.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == delivery.Id && d.Attempts == delivery.Attempts, cancellationToken);
            if (stored is null || row is null)
            {
                return;
            }

            Note(row, result, bytes, duration);
            if (!row.Manual)
            {
                Advance(context, stored, row, result);
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    /// <summary>The gate refuses the hook: it is marked stopped, and what waited is given up, until it gets a new secret or is resumed.</summary>
    public async Task StopAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await context.Webhooks.Where(h => h.Id == webhookId)
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Stopped), cancellationToken);
        await CancelAsync(context, webhookId, manualOnly: false, cancellationToken);
    }

    /// <summary>An attempt could not be made at all (a damaged row, say): it counts as a failure, and what was asked for is given up.</summary>
    public async Task FaultAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await CancelAsync(context, webhookId, manualOnly: true, cancellationToken);
        if (await context.Webhooks.SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken) is { } webhook)
        {
            CountFailure(context, webhook, time.GetUtcNow());
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    internal static Task CancelAsync(VitalStreamDbContext context, Guid webhookId, bool manualOnly, CancellationToken cancellationToken) =>
        context.WebhookDeliveries
            .Where(d => d.WebhookId == webhookId && d.Status == WebhookDeliveryStatus.Pending && (d.Manual || !manualOnly))
            .ExecuteUpdateAsync(
                u => u.SetProperty(d => d.Status, WebhookDeliveryStatus.Failed).SetProperty(d => d.Failure, WebhookSendResult.Cancelled),
                cancellationToken);

    private void Note(WebhookDelivery row, WebhookSendResult result, long bytes, TimeSpan duration)
    {
        row.Attempts++;
        row.SentBytes += bytes;
        row.HttpStatus = result.HttpStatus;
        row.Failure = result.Failure;
        row.DurationMs = (int)Math.Min(duration.TotalMilliseconds, int.MaxValue);
        row.LastAttemptAt = time.GetUtcNow();
        row.Status = result.Succeeded ? WebhookDeliveryStatus.Delivered
            : row.Manual ? WebhookDeliveryStatus.Failed
            : WebhookDeliveryStatus.Pending;
    }

    private void Advance(VitalStreamDbContext context, Webhook webhook, WebhookDelivery row, WebhookSendResult result)
    {
        var now = time.GetUtcNow();
        if (result.Succeeded)
        {
            webhook.Cursor = row.Event == WebhookEvent.Resync ? row.ThroughSeq : Math.Max(webhook.Cursor, row.ThroughSeq);
            webhook.CaughtUpAt = row.Event == WebhookEvent.Resync ? now : webhook.CaughtUpAt;
            webhook.ConsecutiveFailures = 0;
            webhook.LastSuccessAt = now;
            webhook.NextAttemptAt = null;
            return;
        }

        if (CountFailure(context, webhook, now))
        {
            // The cursor stays: resuming starts a new delivery at the same place.
            row.Status = WebhookDeliveryStatus.Failed;
        }
    }

    // True when that was one too many and the hook is paused.
    private static bool CountFailure(VitalStreamDbContext context, Webhook webhook, DateTimeOffset now)
    {
        webhook.ConsecutiveFailures++;
        webhook.NextAttemptAt = now + WebhookPolicy.Backoff(webhook.ConsecutiveFailures);
        if (webhook.ConsecutiveFailures < WebhookPolicy.MaxConsecutiveFailures || webhook.State != WebhookState.Active)
        {
            return false;
        }

        webhook.State = WebhookState.Failing;
        context.Notices.Add(NoticeRows.New(webhook.UserId, NoticeKind.WebhookPaused, now, credentialId: webhook.CredentialId));
        return true;
    }
}
