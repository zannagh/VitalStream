// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Reads a hook's part of the change feed: which range comes next, and the records and keys of a range.</summary>
internal static class WebhookRange
{
    /// <summary>The last change number of the next delivery after the cursor, and whether the range holds any record.</summary>
    public static async Task<(long Through, bool HasRecords)> NextAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, CancellationToken cancellationToken)
    {
        var newest = await SampleQueries.NewestChangeAsync(context, cancellationToken);
        var from = From(webhook);
        if (newest <= from)
        {
            return (from, false);
        }

        var rows = await RowsAsync(context, credential, from, newest, WebhookPolicy.MaxRecords + 1, cancellationToken);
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

        return (fitting < rows.Count ? rows[fitting - 1].ChangeSeq : newest, rows.Count > 0);
    }

    /// <summary>Where the next delivery starts: the cursor, but never before the (tagged) start, whatever the database says.</summary>
    public static long From(Webhook webhook) => Math.Max(webhook.Cursor, webhook.StartSeq);

    /// <summary>The body of a delivery, read again for every attempt; nothing of it is kept.</summary>
    public static async Task<byte[]> BodyAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var chosen = await RowsAsync(context, credential, Math.Max(delivery.AfterSeq, webhook.StartSeq), delivery.ThroughSeq, WebhookPolicy.MaxRecords, cancellationToken);
        var rows = await SampleQueries.WithPayloadsAsync(context, chosen, cancellationToken);
        var keyIds = rows.Where(r => r.Ciphertext is not null).Select(r => r.DataKeyId).Distinct().ToList();
        var dataKeys = await context.DataKeys.AsNoTracking().Where(k => keyIds.Contains(k.Id)).ToListAsync(cancellationToken);
        var epochs = dataKeys.Select(k => (k.Group, k.GroupEpoch)).ToHashSet();
        var wraps = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credential.Id)
            .ToListAsync(cancellationToken);
        return WebhookBody.Records(webhook, delivery, credential, [.. wraps.Where(w => epochs.Contains((w.Group!.Value, w.GroupEpoch!.Value)))], dataKeys, rows);
    }

    private static Task<List<ReadRow>> RowsAsync(VitalStreamDbContext context, ApiCredential credential, long after, long through, int take, CancellationToken cancellationToken) =>
        SampleQueries.ChangesAsync(context, [.. CredentialScopes.HookGroups(credential.Scopes)], after, through, take, cancellationToken);
}
