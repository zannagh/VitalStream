// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Credentials;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Webhooks;

/// <summary>
/// Webhooks, managed from a web session. Making one, a new secret and resuming one need the passphrase typed within the
/// step-up window, since they start data leaving the server. Pausing and deleting need only a sign-in, so a hook can be
/// stopped at once; deleting one as leaked also rotates its groups and needs the step-up.
/// </summary>
public static class WebhookEndpoints
{
    public static void MapWebhooks(this RouteGroupBuilder account)
    {
        account.MapGet("/webhooks", ListAsync);
        account.MapPost("/webhooks", CreateAsync).RequireOwnerStepUp();
        account.MapPost("/webhooks/{id:guid}/rotate", RotateAsync).RequireRecentPassphrase();
        account.MapPost("/webhooks/{id:guid}/resume", ResumeAsync).RequireRecentPassphrase();
        account.MapPost("/webhooks/{id:guid}/pause", PauseAsync);
        account.MapPost("/webhooks/{id:guid}/delete", DeleteAsync);
        account.MapPost("/webhooks/{id:guid}/location-events", SetLocationEventsAsync);
    }

    internal static async Task<IResult> ListAsync(
        RequestUser user, IDbContextFactory<VitalStreamDbContext> contexts, WebhookGate gate, TimeProvider time, CancellationToken cancellationToken)
    {
        if (user.UserId is null)
        {
            return Results.Unauthorized();
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return Results.Ok(await WebhookViews.ListAsync(context, gate, time, cancellationToken));
    }

    internal static async Task<IResult> CreateAsync(
        HttpContext http,
        WebhookRequest? body,
        RequestUser user,
        KeyVault vault,
        WebhookIssuer issuer,
        PhoneKeyedAccount phoneKeyed,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Spec(body) is not { } spec)
        {
            return Results.BadRequest();
        }

        // On a phone-keyed account the hook is made without keys and waits for the phone's approval.
        var forPhone = await phoneKeyed.IsAsync(cancellationToken);
        IWebhookKeySource source = forPhone ? new PhoneApprovalKeySource() : new SessionKeySource(vault, user.SessionId!.Value);
        var (outcome, issued) = await issuer.IssueAsync(user.UserId!.Value, source, spec, existing: null, cancellationToken);
        return Answer(outcome, issued, forPhone);
    }

    internal static async Task<IResult> RotateAsync(
        HttpContext http, Guid id, WebhookRotation? body, RequestUser user, KeyVault vault, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        byte[]? publicKey = null;
        if (!string.IsNullOrEmpty(body?.PublicKey) && !ClientPublicKey.TryParse(body.PublicKey, out publicKey))
        {
            return Results.BadRequest();
        }

        var (outcome, issued) = await webhooks.RotateAsync(user.UserId!.Value, new SessionKeySource(vault, user.SessionId!.Value), id, publicKey, groups: null, cancellationToken);
        return Answer(outcome, issued);
    }

    internal static Task<IResult> PauseAsync(Guid id, RequestUser user, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, true, user, webhooks, cancellationToken);

    internal static Task<IResult> ResumeAsync(Guid id, RequestUser user, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, false, user, webhooks, cancellationToken);

    internal static async Task<IResult> DeleteAsync(
        Guid id, RevokeRequest? body, RequestUser user, KeyVault vault, WebhookDeletion webhooks, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        var leaked = body?.Reason == RevokeRequest.Leaked;
        if (!leaked && body?.Reason != RevokeRequest.Routine)
        {
            return Results.BadRequest();
        }

        if (leaked && !vault.HasRecentPassphrase(sessionId, userId))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await webhooks.DeleteAsync(userId, sessionId, id, leaked, cancellationToken) switch
        {
            RevokeOutcome.Revoked => Results.NoContent(),
            RevokeOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(),
        };
    }

    internal static WebhookSpec? Spec(WebhookRequest? body)
    {
        if (body?.Groups is not { Count: > 0 and <= 64 } names || !AccountNames.TryNormalize(body.Name, out var name)
            || body.ExpiresInDays is < 1 or > WebhookPolicy.MaxLifetimeDays || !WebhookUrl.TryNormalize(body.Url, out var url)
            || !ClientPublicKey.TryParse(body.PublicKey, out var publicKey))
        {
            return null;
        }

        var groups = new SortedSet<TypeGroup>();
        foreach (var text in names)
        {
            // Location and device data show where and when the owner was, so they need the owner's confirmation.
            var confirmed = !ContextData.IsContextGroup(text) || body.ConfirmedGroups?.Contains(text) == true;
            if (!TypeGroupNames.TryParse(text, out var group) || !confirmed)
            {
                return null;
            }

            groups.Add(group);
        }

        // Which location records it sends: only with the location group, and a collect window only with track points.
        var collect = body.CollectMinutes ?? 0;
        if (WebhookLocationEvents.Parse(body.LocationEvents) is not { } events || !WebhookLocationEvents.CollectFits(events, collect)
            || (!groups.Contains(TypeGroup.Location) && (body.LocationEvents is not null || collect != 0)))
        {
            return null;
        }

        return new WebhookSpec(name, url, publicKey, [.. groups], body.ExpiresInDays) { LocationEvents = events, CollectMinutes = collect };
    }

    // Leaving a type out needs nothing more; adding one needs the passphrase typed recently, as making the hook did.
    internal static async Task<IResult> SetLocationEventsAsync(
        Guid id, WebhookLocationChoice? body, RequestUser user, KeyVault vault, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || user.SessionId is not { } sessionId)
        {
            return Results.Unauthorized();
        }

        var mayWiden = vault.HasRecentPassphrase(sessionId, userId);
        return await webhooks.SetLocationEventsAsync(userId, id, body?.LocationEvents, body?.CollectMinutes ?? 0, mayWiden, cancellationToken) switch
        {
            null => Results.BadRequest(),
            PauseOutcome.Done => Results.NoContent(),
            PauseOutcome.Refused => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.NotFound(),
        };
    }

    internal static IResult Answer(WebhookOutcome outcome, IssuedWebhook? issued, bool awaitsPhone = false) => outcome switch
    {
        WebhookOutcome.Done => Results.Ok(new CreatedWebhookView(issued!.Id, issued.Secret, WebhookViews.Expiry(issued.ExpiresAt), awaitsPhone)),
        WebhookOutcome.NotFound => Results.NotFound(),
        WebhookOutcome.TooMany => Results.StatusCode(StatusCodes.Status422UnprocessableEntity),
        WebhookOutcome.TooOften => Results.StatusCode(StatusCodes.Status429TooManyRequests),
        WebhookOutcome.PortRefused => Results.BadRequest(),
        _ => Results.Conflict(),
    };

    private static async Task<IResult> SetPausedAsync(Guid id, bool paused, RequestUser user, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return Results.Unauthorized();
        }

        return await webhooks.SetPausedAsync(userId, id, paused, cancellationToken) switch
        {
            PauseOutcome.Done => Results.NoContent(),
            PauseOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(),
        };
    }
}
