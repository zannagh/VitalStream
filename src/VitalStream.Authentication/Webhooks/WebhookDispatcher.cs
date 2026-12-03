// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Makes one attempt for one webhook, if it has something to send. A lease in the database gives a hook one attempt at a
/// time. What the owner asked for (pings, redeliveries) goes first and is tried once; otherwise the next range after the
/// cursor is tried until it is delivered, so nothing is skipped and the order holds. The gate
/// (<see cref="WebhookGate"/>) is asked again right before every attempt.
/// </summary>
public sealed class WebhookDispatcher(
    BoundContextFactory contexts,
    WebhookGate gate,
    InstanceKeys instance,
    IWebhookSender sender,
    WebhookResults results,
    TimeProvider time)
{
    /// <summary>True when an attempt was made.</summary>
    public async Task<bool> RunAsync(Guid userId, Guid webhookId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var until = now + WebhookPolicy.Lease;
        await using var context = contexts.For(userId);
        await DamagedRows.MarkAsync(context, userId, cancellationToken);
        var leased = await context.Webhooks
            .Where(h => h.Id == webhookId && (h.LeasedUntil == null || h.LeasedUntil <= now))
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.LeasedUntil, until), cancellationToken);
        if (leased == 0)
        {
            return false;
        }

        try
        {
            return await WebhookBudget.MaySendAsync(context, now, cancellationToken) && await AttemptAsync(context, webhookId, now, cancellationToken);
        }
        finally
        {
            await context.Webhooks.Where(h => h.Id == webhookId && h.LeasedUntil == until)
                .ExecuteUpdateAsync(u => u.SetProperty(h => h.LeasedUntil, (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    private async Task<bool> AttemptAsync(VitalStreamDbContext context, Guid webhookId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
        var credential = webhook is null ? null : await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == webhook.CredentialId, cancellationToken);
        if (webhook is null || credential is null)
        {
            return false;
        }

        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        if (!gate.Allows(webhook, credential, epoch) || credential.PublicKey is null
            || await ChooseAsync(context, webhook, credential, now, cancellationToken) is not { } delivery)
        {
            return false;
        }

        var body = delivery.Event == WebhookEvent.Ping
            ? WebhookBody.Ping(webhook, delivery)
            : await WebhookRange.BodyAsync(context, webhook, credential, delivery, cancellationToken);
        var started = Stopwatch.GetTimestamp();
        var result = await sender.SendAsync(Sign(webhook, delivery, body, now), cancellationToken);
        await results.RecordAsync(webhook, delivery, result, body.Length, Stopwatch.GetElapsedTime(started), cancellationToken);
        return true;
    }

    // What the owner asked for, else the automatic delivery waiting, else a new one for the next range.
    private async Task<WebhookDelivery?> ChooseAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var waiting = await context.WebhookDeliveries.AsNoTracking()
            .Where(d => d.WebhookId == webhook.Id && d.Status == WebhookDeliveryStatus.Pending)
            .OrderByDescending(d => d.Manual).ThenBy(d => d.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (waiting is { Manual: true })
        {
            return waiting;
        }

        if (!gate.IsActive(webhook) || webhook.NextAttemptAt > now)
        {
            return null;
        }

        if (waiting is not null)
        {
            return waiting;
        }

        var (through, hasRecords) = await WebhookRange.NextAsync(context, webhook, credential, cancellationToken);
        if (!hasRecords)
        {
            if (through > webhook.Cursor)
            {
                await context.Webhooks.Where(h => h.Id == webhook.Id && h.Cursor == webhook.Cursor)
                    .ExecuteUpdateAsync(u => u.SetProperty(h => h.Cursor, through), cancellationToken);
            }

            return null;
        }

        var delivery = new WebhookDelivery
        {
            Id = Guid.NewGuid(), UserId = webhook.UserId, WebhookId = webhook.Id, Event = WebhookEvent.Records,
            AfterSeq = WebhookRange.From(webhook), ThroughSeq = through, CreatedAt = now,
        };
        context.WebhookDeliveries.Add(delivery);
        await context.SaveChangesAsync(cancellationToken);
        return delivery;
    }

    private WebhookMessage Sign(Webhook webhook, WebhookDelivery delivery, byte[] body, DateTimeOffset now)
    {
        var timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var key = WebhookSigningKey.Open(instance.Pepper, webhook.UserId, webhook.CredentialId, webhook.SealedSigningKey);
        try
        {
            var signature = "v1=" + Convert.ToHexStringLower(WebhookSigningKey.Sign(key, delivery.Id.ToString("D"), timestamp, body));
            return new WebhookMessage(webhook.Url, delivery.Id, delivery.Event == WebhookEvent.Ping ? "ping" : "records", timestamp, signature, body);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
