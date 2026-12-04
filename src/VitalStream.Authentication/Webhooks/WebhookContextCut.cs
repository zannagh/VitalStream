// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Which stored context records (the location and device groups) a hook may carry. They go only while the account has
/// context data on, which takes both the database flag and the anchored manifest listing the groups, so a database
/// writer cannot turn it on. A range looked at while it is off is passed over for good: the hook's
/// <see cref="Webhook.ContextSkippedThrough"/> moves past it, so neither turning it on again, a retry nor a resync sends
/// those records later. Deletions are tombstones without data and always go.
/// </summary>
internal readonly record struct WebhookContextCut(bool On, long SkippedThrough)
{
    /// <summary>Stored records of <paramref name="group"/> count only after this change number; null when nothing is cut.</summary>
    public long? StoredAfter(TypeGroup group) =>
        group is not (TypeGroup.Location or TypeGroup.Device) ? null : On ? SkippedThrough : long.MaxValue;

    /// <summary>The cut as it is now, read again from the database.</summary>
    public static async Task<WebhookContextCut> ReadAsync(
        VitalStreamDbContext context,
        ManifestAnchors anchors,
        Guid userId,
        Guid webhookId,
        CancellationToken cancellationToken)
    {
        var account = await context.Users.Select(u => new { u.ContextDataEnabled, u.Manifest }).SingleAsync(cancellationToken);
        var skipped = await context.Webhooks.Where(h => h.Id == webhookId).Select(h => h.ContextSkippedThrough).SingleAsync(cancellationToken);
        var anchor = account.ContextDataEnabled && account.Manifest is { } manifest ? anchors.Check(userId, manifest) : null;
        var on = anchor is not null && ContextData.Groups.All(anchor.GroupEpochs.ContainsKey);
        return new WebhookContextCut(on, skipped);
    }

    /// <summary>While off, passes over the context records up to <paramref name="through"/> for good, and returns the cut that holds then.</summary>
    public async Task<WebhookContextCut> SkipAsync(VitalStreamDbContext context, Guid webhookId, long through, CancellationToken cancellationToken)
    {
        if (On || through <= SkippedThrough)
        {
            return this;
        }

        await context.Webhooks.Where(h => h.Id == webhookId && h.ContextSkippedThrough < through)
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.ContextSkippedThrough, through), cancellationToken);
        return this with { SkippedThrough = through };
    }
}
