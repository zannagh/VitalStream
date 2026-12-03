// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>Tells owners of webhooks that delivered nothing for <see cref="WebhookPolicy.IdleNotice"/>; they are not stopped.</summary>
internal static class WebhookIdleNotices
{
    public static async Task AddAsync(BoundContextFactory contexts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = now - WebhookPolicy.IdleNotice;
        List<Guid> owners;
        await using (var all = contexts.For(null))
        {
            owners = await all.Webhooks.IgnoreQueryFilters()
                .Where(h => (h.LastSuccessAt ?? h.CreatedAt) <= before && (h.IdleNotifiedAt == null || h.IdleNotifiedAt <= before))
                .Select(h => h.UserId).Distinct().ToListAsync(cancellationToken);
        }

        foreach (var userId in owners)
        {
            await using var context = contexts.For(userId);
            await DamagedRows.MarkAsync(context, userId, cancellationToken);
            var idle = await context.Webhooks
                .Where(h => (h.LastSuccessAt ?? h.CreatedAt) <= before && (h.IdleNotifiedAt == null || h.IdleNotifiedAt <= before))
                .ToListAsync(cancellationToken);
            foreach (var webhook in idle)
            {
                webhook.IdleNotifiedAt = now;
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.WebhookIdle, now, credentialId: webhook.CredentialId));
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
