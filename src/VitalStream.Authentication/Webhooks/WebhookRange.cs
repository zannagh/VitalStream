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
        if (newest <= webhook.Cursor)
        {
            return (webhook.Cursor, false);
        }

        var rows = await RowsAsync(context, credential, webhook.Cursor, newest, WebhookPolicy.MaxRecords + 1, cancellationToken);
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

    /// <summary>The body of a delivery, read again for every attempt; nothing of it is kept.</summary>
    public static async Task<byte[]> BodyAsync(VitalStreamDbContext context, Webhook webhook, ApiCredential credential, WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var chosen = await RowsAsync(context, credential, delivery.AfterSeq, delivery.ThroughSeq, WebhookPolicy.MaxRecords, cancellationToken);
        var rows = await SampleQueries.WithPayloadsAsync(context, chosen, cancellationToken);
        return WebhookBody.Of(webhook, delivery, await SealedEnvelope.LoadAsync(context, credential, rows, cancellationToken));
    }

    private static Task<List<ReadRow>> RowsAsync(VitalStreamDbContext context, ApiCredential credential, long after, long through, int take, CancellationToken cancellationToken) =>
        SampleQueries.ChangesAsync(context, [.. CredentialScopes.HookGroups(credential.Scopes)], after, through, take, cancellationToken);
}
