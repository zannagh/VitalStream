// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.CredentialGrants;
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
/// before every attempt, since building a body takes time in which the owner may stop the hook. Stored location and
/// device records go only while context data is on (<see cref="WebhookContextCut"/>): that is asked when a range is
/// chosen and again for every attempt, so turning it off between the two still holds them back; while it is not vouched
/// for, a hook that carries a context group waits.
/// </summary>
public sealed class WebhookDispatcher(
    BoundContextFactory contexts,
    WebhookGate gate,
    InstanceKeys instance,
    ManifestAnchors anchors,
    IWebhookSender sender,
    WebhookResults results,
    WebhookIntegrity integrity,
    CredentialGrantAccess grants,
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

        if (await BodyAsync(context, webhook, credential, delivery, cancellationToken) is not { } built)
        {
            return false;
        }

        var (body, cut) = built;
        if (!await WebhookBudget.TrySendAsync(context, userId, body.Length, now, cancellationToken))
        {
            return false;
        }

        var message = Sign(webhook, delivery, body, now);
        if (!await StillAllowedAsync(context, webhook, delivery, cut, cancellationToken))
        {
            return false;
        }

        var started = Stopwatch.GetTimestamp();
        var result = await sender.SendAsync(message, cancellationToken);
        await results.RecordAsync(webhook, delivery, result, body.Length, Stopwatch.GetElapsedTime(started), cancellationToken);
        return true;
    }

    private bool MaySend(Webhook webhook, WebhookDelivery delivery) => delivery.Event == WebhookEvent.Ping || gate.IsActive(webhook);

    // Records are cut as context data stands now; while it is off, the delivery's range is passed over for good. After the
    // move to phone keys, records go, manual redeliveries too, only under a grant in force, whose wraps they carry. Null
    // when nothing may go now.
    private async Task<(byte[] Body, WebhookContextCut Cut)?> BodyAsync(
        VitalStreamDbContext context,
        Webhook webhook,
        ApiCredential credential,
        WebhookDelivery delivery,
        CancellationToken cancellationToken)
    {
        if (delivery.Event != WebhookEvent.Records)
        {
            return (WebhookBody.Of(webhook, delivery, envelope: null), default);
        }

        if (await ReaderAsync(context, credential, cancellationToken) is not { } reader)
        {
            return null;
        }

        if (await WebhookContextCut.ReadAsync(context, anchors, webhook.UserId, webhook.Id, cancellationToken) is not { } read || read.Holds(credential)
            || await read.SkipAsync(context, integrity, webhook.Id, delivery.ThroughSeq, cancellationToken) is not { } cut)
        {
            return null;
        }

        return (await WebhookRange.BodyAsync(context, webhook, credential, reader, delivery, cut, cancellationToken), cut);
    }

    // The hook's own wraps while the server holds the keys; after the move, its grant's, or none.
    private async Task<SealedReader?> ReaderAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken) =>
        !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken) ? SealedReader.Of(credential)
        : (await grants.InForceAsync(context, credential, cancellationToken))?.Reader;

    // The gate on the rows as they are now, the location choice the body was cut under, and context data not turned off since.
    private async Task<bool> StillAllowedAsync(VitalStreamDbContext context, Webhook webhook, WebhookDelivery delivery, WebhookContextCut cut, CancellationToken cancellationToken)
    {
        if (await AllowedAsync(context, webhook.Id, cancellationToken) is not { } again || again.Webhook.CredentialId != webhook.CredentialId
            || !MaySend(again.Webhook, delivery) || !WebhookLocationEvents.SameChoice(again.Webhook, webhook))
        {
            return false;
        }

        return !cut.On || (await WebhookContextCut.ReadAsync(context, anchors, webhook.UserId, webhook.Id, cancellationToken))?.On == true;
    }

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

    // After the move to phone keys, a hook sends only under a grant in force; until then what comes queues (docs/phone-keys.md).
    private async Task<bool> HoldsKeysAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken) =>
        !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken)
        || (await grants.GroupsAsync(context, credential, cancellationToken)).Count > 0;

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

        if (!gate.IsActive(webhook) || webhook.NextAttemptAt > now || !await HoldsKeysAsync(context, credential, cancellationToken))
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

    // While context data is off, its stored records in the range are passed over, before anything is queued. The newest
    // change is read before the switch, so a record stored after it came on again is beyond the range and never passed over.
    private async Task<WebhookDelivery?> NextAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var newest = await SampleQueries.NewestChangeAsync(context, cancellationToken);
        if (await WebhookContextCut.ReadAsync(context, anchors, webhook.UserId, webhook.Id, cancellationToken) is not { } cut || cut.Holds(credential))
        {
            return null;
        }

        var (through, hasRecords, wait) = await WebhookRange.NextAsync(context, webhook, credential, cut, newest, now, cancellationToken);
        if (wait || await cut.SkipAsync(context, integrity, webhook.Id, through, cancellationToken) is null)
        {
            return null;
        }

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
