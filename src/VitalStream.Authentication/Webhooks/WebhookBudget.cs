// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>The account's delivery limits, counted from its delivery log (context bound to the account).</summary>
internal static class WebhookBudget
{
    public static async Task<bool> MaySendAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var minute = now.AddMinutes(-1);
        if (await context.WebhookDeliveries.CountAsync(d => d.LastAttemptAt > minute, cancellationToken) >= WebhookPolicy.AccountAttemptsPerMinute)
        {
            return false;
        }

        var day = now.AddDays(-1);
        return await context.WebhookDeliveries.Where(d => d.LastAttemptAt > day).SumAsync(d => d.SentBytes, cancellationToken) < WebhookPolicy.AccountDailyBytes;
    }

    /// <summary>Whether a ping or redelivery may be queued now.</summary>
    public static async Task<bool> MayAskAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var minute = now.AddMinutes(-1);
        return await context.WebhookDeliveries
            .Where(d => d.Manual && (d.CreatedAt > minute || d.Status == WebhookDeliveryStatus.Pending))
            .CountAsync(cancellationToken) < WebhookPolicy.AccountManualPerMinute;
    }
}
