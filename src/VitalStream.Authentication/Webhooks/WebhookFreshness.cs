// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Whether a hook may have missed deletions: their markers are purged, so one that was behind for longer than they live
/// cannot know. A hook with nothing to deliver is noted as caught up at least hourly, but never one already behind.
/// </summary>
internal static class WebhookFreshness
{
    public static bool NeedsResync(Webhook webhook, DateTimeOffset now) => now - webhook.CaughtUpAt >= WebhookPolicy.ResyncAfter;

    /// <summary>Notes every hook that has nothing left to deliver as caught up now.</summary>
    public static Task SweepAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var fresh = now - WebhookPolicy.ResyncAfter;
        return context.Webhooks.IgnoreQueryFilters()
            .Where(h => h.CaughtUpAt > fresh && !context.Samples.IgnoreQueryFilters().Any(s => s.UserId == h.UserId && s.ChangeSeq > h.Cursor))
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.CaughtUpAt, now), cancellationToken);
    }
}
