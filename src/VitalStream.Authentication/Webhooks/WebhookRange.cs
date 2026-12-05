// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Reads a hook's part of the change feed: which range comes next, and the records and keys of a range. A range is cut
/// from the feed as before, along the same bounded walk; the location records the hook does not take
/// (<see cref="WebhookLocationEvents"/>) are then left out of it, so order and limits hold and the cursor passes them.
/// </summary>
internal static class WebhookRange
{
    /// <summary>
    /// The last change number (at most <paramref name="newest"/>) of the next delivery after the cursor, whether the range
    /// holds a record the hook sends, and whether it should wait: its collect window holds a range that is not full while
    /// the oldest record to send was stored less than the window ago.
    /// </summary>
    public static async Task<(long Through, bool HasRecords, bool Wait)> NextAsync(
        VitalStreamDbContext context,
        Webhook webhook,
        ApiCredential credential,
        WebhookContextCut cut,
        long newest,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var from = From(webhook);
        if (newest <= from)
        {
            return (from, false, false);
        }

        var rows = await RowsAsync(context, credential, cut, from, newest, WebhookPolicy.MaxRecords + 1, cancellationToken);
        var fitting = 0;
        var bytes = 0L;
        foreach (var row in rows.Take(WebhookPolicy.MaxRecords))
        {
            bytes += row.Deleted || row.TooLarge ? 0 : row.CiphertextBytes;
            if (fitting > 0 && bytes > WebhookPolicy.MaxBodyCiphertext)
            {
                break;
            }

            fitting++;
        }

        var sent = rows.Take(fitting).Where(r => WebhookLocationEvents.Goes(webhook, r)).ToList();
        var wait = webhook.CollectMinutes > 0 && sent.Count > 0 && fitting == rows.Count
            && sent.Min(r => r.UploadedAt) > now.AddMinutes(-webhook.CollectMinutes);
        return (fitting < rows.Count ? rows[fitting - 1].ChangeSeq : newest, sent.Count > 0, wait);
    }

    /// <summary>Where the next delivery starts: the cursor, but never before the (tagged) start, whatever the database says.</summary>
    public static long From(Webhook webhook) => Math.Max(webhook.Cursor, webhook.StartSeq);

    /// <summary>
    /// The body of a delivery, read again for every attempt; nothing of it is kept. The cut is never wider than the one the
    /// range was chosen under, so the records still fit the range's limits.
    /// </summary>
    public static async Task<byte[]> BodyAsync(
        VitalStreamDbContext context,
        Webhook webhook,
        ApiCredential credential,
        WebhookDelivery delivery,
        WebhookContextCut cut,
        CancellationToken cancellationToken)
    {
        var after = Math.Max(delivery.AfterSeq, webhook.StartSeq);
        var range = await RowsAsync(context, credential, cut, after, delivery.ThroughSeq, WebhookPolicy.MaxRecords, cancellationToken);
        var chosen = range.Where(r => WebhookLocationEvents.Goes(webhook, r)).ToList();
        var rows = await SampleQueries.WithPayloadsAsync(context, chosen, cancellationToken);
        return WebhookBody.Of(webhook, delivery, await SealedEnvelope.LoadAsync(context, credential, rows, cancellationToken));
    }

    private static Task<List<ReadRow>> RowsAsync(
        VitalStreamDbContext context,
        ApiCredential credential,
        WebhookContextCut cut,
        long after,
        long through,
        int take,
        CancellationToken cancellationToken) =>
        SampleQueries.ChangesAsync(context, [.. CredentialScopes.HookGroups(credential.Scopes)], after, through, take, cut.StoredAfter, cancellationToken);
}
