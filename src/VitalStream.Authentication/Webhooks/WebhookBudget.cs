// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// The account's limits (context bound to the account), counted per minute or day in a table of their own, so deleting
/// a webhook or its log frees nothing.
/// </summary>
internal static class WebhookBudget
{
    /// <summary>Counts one attempt of <paramref name="bytes"/>; false when it is over a limit.</summary>
    public static async Task<bool> TrySendAsync(VitalStreamDbContext context, Guid userId, long bytes, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var day = Day(now);
        var sent = await context.WebhookUsages
            .Where(u => u.Meter == WebhookMeter.BytesPerDay && u.WindowStart == day)
            .SumAsync(u => u.Used, cancellationToken);
        return sent + bytes <= WebhookPolicy.AccountDailyBytes
            && await ChargeAsync(context, userId, WebhookMeter.AttemptsPerMinute, Guid.Empty, Minute(now), 1, cancellationToken) <= WebhookPolicy.AccountAttemptsPerMinute
            && await ChargeAsync(context, userId, WebhookMeter.BytesPerDay, Guid.Empty, day, bytes, cancellationToken) <= WebhookPolicy.AccountDailyBytes;
    }

    /// <summary>Counts one ping or redelivery; false when the account asked for too many.</summary>
    public static async Task<bool> TryAskAsync(VitalStreamDbContext context, Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await ChargeAsync(context, userId, WebhookMeter.AsksPerMinute, Guid.Empty, Minute(now), 1, cancellationToken) <= WebhookPolicy.AccountManualPerMinute;

    /// <summary>Counts making a webhook, or a new secret of <paramref name="rotated"/>; false when there were too many today.</summary>
    public static async Task<bool> TryIssueAsync(VitalStreamDbContext context, Guid userId, Guid? rotated, DateTimeOffset now, CancellationToken cancellationToken) =>
        await ChargeAsync(context, userId, WebhookMeter.IssuesPerDay, Guid.Empty, Day(now), 1, cancellationToken) <= WebhookPolicy.IssuesPerDay
        && (rotated is not { } id
            || await ChargeAsync(context, userId, WebhookMeter.RotationsPerDay, id, Day(now), 1, cancellationToken) <= WebhookPolicy.RotationsPerDay);

    private static DateTimeOffset Minute(DateTimeOffset now) => new(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);

    private static DateTimeOffset Day(DateTimeOffset now) => new(now.UtcTicks - (now.UtcTicks % TimeSpan.TicksPerDay), TimeSpan.Zero);

    private static async Task<long> ChargeAsync(
        VitalStreamDbContext context, Guid userId, WebhookMeter meter, Guid scope, DateTimeOffset window, long amount, CancellationToken cancellationToken)
    {
        var name = meter.ToString();
        var used = await context.Database.SqlQuery<long>(
            $"""
            INSERT INTO webhook_usage (user_id, meter, scope, window_start, used) VALUES ({userId}, {name}, {scope}, {window}, {amount})
            ON CONFLICT (user_id, meter, scope, window_start) DO UPDATE SET used = webhook_usage.used + EXCLUDED.used
            RETURNING used AS "Value"
            """).ToListAsync(cancellationToken);
        return used.Single();
    }
}
