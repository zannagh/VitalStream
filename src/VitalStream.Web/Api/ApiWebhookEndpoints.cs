// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Identity;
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
        hooks.MapGet("/keys", KeysAsync).Produces<ApiManagementKeys>().Produces(StatusCodes.Status403Forbidden).Produces(StatusCodes.Status409Conflict);
        hooks.MapGet("/{id:guid}", GetAsync).Produces<WebhookView>().Produces(StatusCodes.Status404NotFound);
        Issues(hooks.MapPost(string.Empty, CreateAsync)).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status422UnprocessableEntity);
        hooks.MapPost("/{id:guid}/rotate", RotateAsync)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status409Conflict);
        Changes(hooks.MapPost("/{id:guid}/pause", PauseAsync), StatusCodes.Status204NoContent);
        Changes(hooks.MapPost("/{id:guid}/resume", ResumeAsync), StatusCodes.Status204NoContent).Produces(StatusCodes.Status409Conflict);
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

    /// <summary>
    /// The group keys this key may hand out: none, as the account's phone holds them (<c>awaitsPhone</c>). Kept so an agent
    /// can learn that the webhooks it makes wait for the phone. An account whose phone does not hold the keys gets 409.
    /// </summary>
    private static async Task<IResult> KeysAsync(ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        var manager = caller.Credential;
        await using (var context = contexts.For(manager.UserId))
        {
            if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
            {
                return Results.Conflict();
            }
        }

        return Results.Ok(new ApiManagementKeys(manager.UserId, manager.Id, manager.KeyEpoch, [], AwaitsPhone: true));
    }

    /// <summary>
    /// Makes a webhook for some of the key's groups. The answer holds its signing secret, once. It is made with no wraps
    /// (any given answer <c>409 phone_keys</c>) and waits paused until the phone approves it; the server picks its key's id.
    /// </summary>
    private static async Task<IResult> CreateAsync(ApiWebhookCreate body, ApiCaller caller, WebhookIssuer issuer, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        if (body.Wraps is { Count: > 0 })
        {
            return PhoneKeysRefusal.Result();
        }

        // The owner confirmed location and device data, if any, when making the management key.
        if (WebhookEndpoints.Spec(new WebhookRequest(body.Name, body.Url, body.PublicKey, body.Groups, body.ExpiresInDays, body.Groups, body.LocationEvents, body.CollectMinutes)) is not { } spec)
        {
            return Results.BadRequest();
        }

        if (!MayGrant(caller, spec.Groups))
        {
            return Forbidden();
        }

        var (outcome, issued) = await issuer.IssueAsync(caller.Credential.UserId, new PhoneApprovalKeySource(caller.Credential.Id), spec, cancellationToken);
        return WebhookEndpoints.Answer(outcome, issued);
    }

    /// <summary>
    /// A new secret needs new wraps, which only the phone could make: every webhook the key may change answers
    /// <c>409 phone_keys</c>. The body is not read.
    /// </summary>
    private static async Task<IResult> RotateAsync(
        Guid id, ApiWebhookReissue body, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, CancellationToken cancellationToken) =>
        await RefusalAsync(id, caller, contexts, gate, cancellationToken) ?? PhoneKeysRefusal.Result();

    private static Task<IResult> PauseAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, true, caller, contexts, gate, webhooks, cancellationToken);

    private static Task<IResult> ResumeAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookLifecycle webhooks, CancellationToken cancellationToken) =>
        SetPausedAsync(id, false, caller, contexts, gate, webhooks, cancellationToken);

    private static async Task<IResult> SetPausedAsync(
        Guid id, bool paused, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, gate, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        return await webhooks.SetPausedByKeyAsync(caller.Credential.UserId, id, paused, cancellationToken) switch
        {
            PauseOutcome.Done => Results.NoContent(),
            PauseOutcome.NotFound => Results.NotFound(),
            _ => Results.Conflict(),
        };
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookDeletion webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, gate, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // Deleting one as leaked is the owner's alone.
        var outcome = await webhooks.DeleteAsync(caller.Credential.UserId, id, asLeaked: false, cancellationToken);
        return outcome == RevokeOutcome.Revoked ? Results.NoContent() : Results.NotFound();
    }

    private static async Task<IResult> PingAsync(
        Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        await RefusalAsync(id, caller, contexts, gate, cancellationToken)
            ?? WebhookDeliveryEndpoints.Answer(await manual.PingAsync(caller.Credential.UserId, id, cancellationToken));

    private static async Task<IResult> RedeliverAsync(
        Guid id, Guid deliveryId, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookManualDeliveries manual, CancellationToken cancellationToken) =>
        await RefusalAsync(id, caller, contexts, gate, cancellationToken)
            ?? WebhookDeliveryEndpoints.Answer(await manual.RedeliverAsync(caller.Credential.UserId, id, deliveryId, cancellationToken));

    private static async Task<IResult> DeliveriesAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, CancellationToken cancellationToken)
    {
        if (!Has(caller, CredentialScopes.ReadDeliveries))
        {
            return Forbidden();
        }

        await using var context = contexts.For(caller.Credential.UserId);
        return await IsVisibleAsync(id, caller, context, gate, cancellationToken) && await WebhookDeliveryEndpoints.LogAsync(context, id, cancellationToken) is { } log
            ? Results.Ok(log)
            : Results.NotFound();
    }

    // Null when the key may change this webhook.
    private static async Task<IResult?> RefusalAsync(Guid id, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        await using var context = contexts.For(caller.Credential.UserId);
        return await IsVisibleAsync(id, caller, context, gate, cancellationToken) ? null : Results.NotFound();
    }

    private static async Task<bool> IsVisibleAsync(Guid id, ApiCaller caller, VitalStreamDbContext context, WebhookGate gate, CancellationToken cancellationToken)
    {
        if (await WebhookLifecycle.StandingAsync(context, gate, id, cancellationToken) != KeyStanding.Sound)
        {
            return false;
        }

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
        var visible = new List<WebhookView>();
        foreach (var hook in all.Where(h => h.Groups.Count > 0 && h.Groups.All(granted.Contains)))
        {
            if (await WebhookLifecycle.StandingAsync(context, gate, hook.Id, cancellationToken) == KeyStanding.Sound)
            {
                visible.Add(hook);
            }
        }

        return visible;
    }

    private static bool MayGrant(ApiCaller caller, IEnumerable<TypeGroup> groups) =>
        !groups.Except(CredentialScopes.GrantGroups(caller.Credential.Scopes)).Any();

    private static bool MayManage(ApiCaller caller) => Has(caller, CredentialScopes.ManageWebhooks);

    private static bool Has(ApiCaller caller, string scope) => caller.Credential.Scopes.Contains(scope, StringComparer.Ordinal);

    private static IResult Forbidden() => Results.StatusCode(StatusCodes.Status403Forbidden);
}
