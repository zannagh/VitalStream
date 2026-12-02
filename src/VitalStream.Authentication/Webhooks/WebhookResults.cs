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
            webhook.Cursor = Math.Max(webhook.Cursor, row.ThroughSeq);
            webhook.ConsecutiveFailures = 0;
            webhook.LastSuccessAt = now;
            webhook.NextAttemptAt = null;
            return;
        }

        webhook.ConsecutiveFailures++;
        webhook.NextAttemptAt = now + WebhookPolicy.Backoff(webhook.ConsecutiveFailures);
        if (webhook.ConsecutiveFailures < WebhookPolicy.MaxConsecutiveFailures || webhook.State != WebhookState.Active)
        {
            return;
        }

        // The cursor stays: resuming starts a new delivery at the same place.
        row.Status = WebhookDeliveryStatus.Failed;
        webhook.State = WebhookState.Failing;
        context.Notices.Add(NoticeRows.New(webhook.UserId, NoticeKind.WebhookPaused, now, credentialId: webhook.CredentialId));
    }
}
