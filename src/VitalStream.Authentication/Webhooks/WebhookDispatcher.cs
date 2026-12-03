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
/// cursor is tried until it is delivered, so nothing is skipped and the order holds. Only an active hook sends records; a
/// ping goes out from a paused one too. The gate (<see cref="WebhookGate"/>) is asked again, on rows read again, right
/// before every attempt, since building a body takes time in which the owner may stop the hook.
/// </summary>
public sealed class WebhookDispatcher(
    BoundContextFactory contexts,
    WebhookGate gate,
    InstanceKeys instance,
    ManifestAnchors anchors,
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
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.LeasedUntil, until).SetProperty(h => h.LastTurnAt, now), cancellationToken);
        if (leased == 0)
        {
            return false;
        }

        try
        {
            return await AttemptAsync(context, userId, webhookId, now, cancellationToken);
        }
        finally
        {
            await context.Webhooks.Where(h => h.Id == webhookId && h.LeasedUntil == until)
                .ExecuteUpdateAsync(u => u.SetProperty(h => h.LeasedUntil, (DateTimeOffset?)null), CancellationToken.None);
        }
    }

    private async Task<bool> AttemptAsync(VitalStreamDbContext context, Guid userId, Guid webhookId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (await AllowedAsync(context, webhookId, cancellationToken) is not { } rows)
        {
            // A lost anchor file refuses everyone until the operator settles it; that marks nothing.
            if (!anchors.IsLost)
            {
                await results.StopAsync(userId, webhookId, cancellationToken);
            }

            return false;
        }

        var (webhook, credential) = rows;
        if (await ChooseAsync(context, webhook, credential, now, cancellationToken) is not { } delivery)
        {
            return false;
        }

        var body = delivery.Event == WebhookEvent.Records
            ? await WebhookRange.BodyAsync(context, webhook, credential, delivery, cancellationToken)
            : WebhookBody.Of(webhook, delivery, envelope: null);
        if (!await WebhookBudget.TrySendAsync(context, userId, body.Length, now, cancellationToken))
        {
            return false;
        }

        var message = Sign(webhook, delivery, body, now);
        if (await AllowedAsync(context, webhookId, cancellationToken) is not { } again || again.Webhook.CredentialId != webhook.CredentialId
            || !MaySend(again.Webhook, delivery))
        {
            return false;
        }

        var started = Stopwatch.GetTimestamp();
        var result = await sender.SendAsync(message, cancellationToken);
        await results.RecordAsync(webhook, delivery, result, body.Length, Stopwatch.GetElapsedTime(started), cancellationToken);
        return true;
    }

    private bool MaySend(Webhook webhook, WebhookDelivery delivery) => delivery.Event == WebhookEvent.Ping || gate.IsActive(webhook);

    // The hook's rows as they are now; null when the gate refuses them.
    private async Task<(Webhook Webhook, ApiCredential Credential)?> AllowedAsync(VitalStreamDbContext context, Guid webhookId, CancellationToken cancellationToken)
    {
        var webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
        var credential = webhook is null ? null : await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == webhook.CredentialId, cancellationToken);
        if (webhook is null || credential is null)
        {
            return null;
        }

        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        return gate.Allows(webhook, credential, epoch) && credential.PublicKey is not null
            ? (webhook, credential)
            : null;
    }

    // What the owner asked for, else the automatic delivery waiting, else a new one for the next range.
    private async Task<WebhookDelivery?> ChooseAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var waiting = await context.WebhookDeliveries.AsNoTracking()
            .Where(d => d.WebhookId == webhook.Id && d.Status == WebhookDeliveryStatus.Pending)
            .OrderByDescending(d => d.Manual).ThenBy(d => d.CreatedAt)
            .ToListAsync(cancellationToken);
        if (waiting.FirstOrDefault(d => d.Manual && MaySend(webhook, d)) is { } asked)
        {
            return asked;
        }

        if (!gate.IsActive(webhook) || webhook.NextAttemptAt > now)
        {
            return null;
        }

        var automatic = waiting.FirstOrDefault(d => !d.Manual);
        if (WebhookFreshness.NeedsResync(webhook, now) && automatic?.Event != WebhookEvent.Resync)
        {
            await WebhookResults.CancelAsync(context, webhook.Id, manualOnly: false, cancellationToken);
            return await AddAsync(context, webhook, WebhookEvent.Resync, webhook.StartSeq, now, cancellationToken);
        }

        return automatic ?? await NextAsync(context, webhook, credential, now, cancellationToken);
    }

    private static async Task<WebhookDelivery?> NextAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (through, hasRecords) = await WebhookRange.NextAsync(context, webhook, credential, cancellationToken);
        if (hasRecords)
        {
            return await AddAsync(context, webhook, WebhookEvent.Records, through, now, cancellationToken);
        }

        await context.Webhooks.Where(h => h.Id == webhook.Id && h.Cursor == webhook.Cursor)
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.Cursor, through).SetProperty(h => h.CaughtUpAt, now), cancellationToken);
        return null;
    }

    private static async Task<WebhookDelivery> AddAsync(
        VitalStreamDbContext context, Webhook webhook, WebhookEvent kind, long through, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var delivery = new WebhookDelivery
        {
            Id = Guid.NewGuid(), UserId = webhook.UserId, WebhookId = webhook.Id, Event = kind,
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
            return new WebhookMessage(webhook.Url, delivery.Id, WebhookBody.NameOf(delivery.Event), timestamp, signature, body);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
