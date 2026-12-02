// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Webhooks;

namespace VitalStream.Web.Api;

/// <summary>
/// The webhook management API. Only a management key reaches it (<see cref="ApiPaths.IsManagement"/>). A key sees and
/// changes only webhooks all of whose groups it may hand out; any other answers 404. It never returns data.
/// </summary>
public static class ApiWebhookEndpoints
{
    public static void MapApiWebhookEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var hooks = api.MapGroup("/webhooks").WithTags("webhooks");
        hooks.MapGet(string.Empty, ListAsync).Produces<IReadOnlyList<WebhookView>>();
        hooks.MapGet("/{id:guid}", GetAsync).Produces<WebhookView>().Produces(StatusCodes.Status404NotFound);
        Issues(hooks.MapPost(string.Empty, CreateAsync)).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status422UnprocessableEntity);
        Issues(hooks.MapPut("/{id:guid}/groups", SetGroupsAsync)).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
        Issues(hooks.MapPost("/{id:guid}/rotate", RotateAsync)).Produces(StatusCodes.Status404NotFound);
        Changes(hooks.MapPost("/{id:guid}/pause", PauseAsync), StatusCodes.Status204NoContent);
        Changes(hooks.MapPost("/{id:guid}/resume", ResumeAsync), StatusCodes.Status204NoContent);
        Changes(hooks.MapDelete("/{id:guid}", DeleteAsync), StatusCodes.Status204NoContent);
        Changes(hooks.MapPost("/{id:guid}/ping", PingAsync), StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status409Conflict).Produces(StatusCodes.Status429TooManyRequests);
        Changes(hooks.MapPost("/{id:guid}/deliveries/{deliveryId:guid}/redeliver", RedeliverAsync), StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status409Conflict).Produces(StatusCodes.Status429TooManyRequests);
        hooks.MapGet("/{id:guid}/deliveries", DeliveriesAsync)
            .Produces<IReadOnlyList<WebhookDeliveryView>>()
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static RouteHandlerBuilder Issues(RouteHandlerBuilder route) => route
        .Produces<CreatedWebhookView>()
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status409Conflict)
        .Produces(StatusCodes.Status429TooManyRequests);

    private static RouteHandlerBuilder Changes(RouteHandlerBuilder route, int success) => route
        .Produces(success)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces(StatusCodes.Status404NotFound);

    private static async Task<IResult> ListAsync(
        ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, TimeProvider time, CancellationToken cancellationToken) =>
        Results.Ok(await VisibleAsync(caller, contexts, gate, time, cancellationToken));

    private static async Task<IResult> GetAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, TimeProvider time, CancellationToken cancellationToken) =>
        (await VisibleAsync(caller, contexts, gate, time, cancellationToken)).SingleOrDefault(h => h.Id == id) is { } hook
            ? Results.Ok(hook)
            : Results.NotFound();

    /// <summary>Makes a webhook for some of the key's groups. The answer holds its secret, once.</summary>
    private static async Task<IResult> CreateAsync(
        WebhookRequest body, ApiCaller caller, BoundContextFactory contexts, WebhookIssuer issuer, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        if (WebhookEndpoints.Spec(body) is not { } spec)
        {
            return Results.BadRequest();
        }

        if (!MayGrant(caller, spec.Groups))
        {
            return Forbidden();
        }

        await using var context = contexts.For(caller.Credential.UserId);
        var source = await ManagementKeySource.LoadAsync(context, caller.Credential, caller.Secret, cancellationToken);
        var (outcome, issued) = await issuer.IssueAsync(caller.Credential.UserId, source, spec, existing: null, cancellationToken);
        return WebhookEndpoints.Answer(outcome, issued);
    }

    /// <summary>Changes a webhook's groups. That makes a new secret, which the answer holds, once.</summary>
    private static async Task<IResult> SetGroupsAsync(
        Guid id, ApiWebhookGroups body, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        var groups = new SortedSet<TypeGroup>();
        foreach (var name in body.Groups ?? [])
        {
            if (!TypeGroupNames.TryParse(name, out var group))
            {
                return Results.BadRequest();
            }

            groups.Add(group);
        }

        if (groups.Count == 0)
        {
            return Results.BadRequest();
        }

        return MayGrant(caller, groups) ? await ReissueAsync(id, [.. groups], caller, contexts, webhooks, cancellationToken) : Forbidden();
    }

    /// <summary>Makes a new secret, which the answer holds, once; the old one is retired.</summary>
    private static Task<IResult> RotateAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        ReissueAsync(id, null, caller, contexts, webhooks, cancellationToken);

    private static async Task<IResult> ReissueAsync(
        Guid id, IReadOnlyList<TypeGroup>? groups, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        await using var context = contexts.For(caller.Credential.UserId);
        var source = await ManagementKeySource.LoadAsync(context, caller.Credential, caller.Secret, cancellationToken);
        var (outcome, issued) = await webhooks.RotateAsync(caller.Credential.UserId, source, id, groups, cancellationToken);
        return WebhookEndpoints.Answer(outcome, issued);
    }

    private static Task<IResult> PauseAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, true, caller, contexts, webhooks, cancellationToken);

    private static Task<IResult> ResumeAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, false, caller, contexts, webhooks, cancellationToken);

    private static async Task<IResult> SetPausedAsync(
        Guid id, bool paused, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        return await webhooks.SetPausedAsync(caller.Credential.UserId, id, paused, cancellationToken) ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // A routine deletion needs no session; deleting one as leaked is the owner's alone.
        var outcome = await webhooks.DeleteAsync(caller.Credential.UserId, Guid.Empty, id, asLeaked: false, cancellationToken);
        return outcome == RevokeOutcome.Revoked ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> PingAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        await RefusalAsync(id, caller, contexts, cancellationToken)
            ?? WebhookDeliveryEndpoints.Answer(await manual.PingAsync(caller.Credential.UserId, id, cancellationToken));

    private static async Task<IResult> RedeliverAsync(
        Guid id, Guid deliveryId, ApiCaller caller, BoundContextFactory contexts, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        await RefusalAsync(id, caller, contexts, cancellationToken)
            ?? WebhookDeliveryEndpoints.Answer(await manual.RedeliverAsync(caller.Credential.UserId, id, deliveryId, cancellationToken));

    private static async Task<IResult> DeliveriesAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (!Has(caller, CredentialScopes.ReadDeliveries))
        {
            return Forbidden();
        }

        await using var context = contexts.For(caller.Credential.UserId);
        return await IsVisibleAsync(id, caller, context, cancellationToken) && await WebhookDeliveryEndpoints.LogAsync(context, id, cancellationToken) is { } log
            ? Results.Ok(log)
            : Results.NotFound();
    }

    // Null when the key may change this webhook.
    private static async Task<IResult?> RefusalAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        await using var context = contexts.For(caller.Credential.UserId);
        return await IsVisibleAsync(id, caller, context, cancellationToken) ? null : Results.NotFound();
    }

    private static async Task<bool> IsVisibleAsync(Guid id, ApiCaller caller, VitalStreamDbContext context, CancellationToken cancellationToken)
    {
        var scopes = await context.Webhooks.Where(h => h.Id == id)
            .Join(context.ApiCredentials, h => h.CredentialId, c => c.Id, (_, c) => c.Scopes)
            .SingleOrDefaultAsync(cancellationToken);
        return scopes is not null && CredentialScopes.HookGroups(scopes) is { Count: > 0 } groups && MayGrant(caller, groups);
    }

    private static async Task<IReadOnlyList<WebhookView>> VisibleAsync(
        ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, TimeProvider time, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.Credential.UserId);
        var granted = CredentialScopes.GrantGroups(caller.Credential.Scopes).Select(TypeGroupNames.NameOf).ToHashSet(StringComparer.Ordinal);
        var all = await WebhookViews.ListAsync(context, gate, time, cancellationToken);
        return [.. all.Where(h => h.Groups.Count > 0 && h.Groups.All(granted.Contains))];
    }

    private static bool MayGrant(ApiCaller caller, IEnumerable<TypeGroup> groups) =>
        !groups.Except(CredentialScopes.GrantGroups(caller.Credential.Scopes)).Any();

    private static bool MayManage(ApiCaller caller) => Has(caller, CredentialScopes.ManageWebhooks);

    private static bool Has(ApiCaller caller, string scope) => caller.Credential.Scopes.Contains(scope, StringComparer.Ordinal);

    private static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);
}
