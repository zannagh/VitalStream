// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;

namespace VitalStream.Web.Webhooks;

/// <summary>A webhook's delivery log, test ping and redelivery. They need a sign-in: the target and groups do not change.</summary>
public static class WebhookDeliveryEndpoints
{
    public const int PageSize = 100;

    public static void MapWebhookDeliveries(this RouteGroupBuilder account)
    {
        account.MapGet("/webhooks/{id:guid}/deliveries", ListAsync);
        account.MapPost("/webhooks/{id:guid}/ping", PingAsync);
        account.MapPost("/webhooks/{id:guid}/deliveries/{deliveryId:guid}/redeliver", RedeliverAsync);
    }

    internal static async Task<IResult> ListAsync(
        Guid id, RequestUser user, IDbContextFactory<VitalStreamDbContext> contexts, CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await LogAsync(context, id, cancellationToken) is { } log ? Results.Ok(log) : Results.NotFound();
    }

    /// <summary>The newest deliveries of the hook, or null when the context's account has no such hook.</summary>
    internal static async Task<IReadOnlyList<WebhookDeliveryView>?> LogAsync(VitalStreamDbContext context, Guid id, CancellationToken cancellationToken)
    {
        if (!await context.Webhooks.AnyAsync(h => h.Id == id, cancellationToken))
        {
            return null;
        }

        var rows = await context.WebhookDeliveries.AsNoTracking()
            .Where(d => d.WebhookId == id)
            .OrderByDescending(d => d.CreatedAt)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(d => new WebhookDeliveryView(
            d.Id,
            d.Event.ToString().ToLowerInvariant(),
            d.Status.ToString().ToLowerInvariant(),
            d.Manual,
            d.Attempts,
            d.HttpStatus,
            d.Failure,
            d.DurationMs,
            d.CreatedAt,
            d.LastAttemptAt))];
    }

    internal static async Task<IResult> PingAsync(Guid id, RequestUser user, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        user.UserId is { } userId ? Answer(await manual.PingAsync(userId, id, cancellationToken)) : Results.Unauthorized();

    internal static async Task<IResult> RedeliverAsync(
        Guid id, Guid deliveryId, RequestUser user, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        user.UserId is { } userId ? Answer(await manual.RedeliverAsync(userId, id, deliveryId, cancellationToken)) : Results.Unauthorized();

    internal static IResult Answer(ManualOutcome outcome) => outcome switch
    {
        ManualOutcome.Queued => Results.Accepted(),
        ManualOutcome.NotFound => Results.NotFound(),
        ManualOutcome.NotActive => Results.Conflict(),
        _ => Results.StatusCode(StatusCodes.Status429TooManyRequests),
    };
}
