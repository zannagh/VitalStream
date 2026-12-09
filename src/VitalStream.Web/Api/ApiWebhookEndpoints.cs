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
        hooks.MapGet("/keys", KeysAsync).Produces<ApiManagementKeys>().Produces(StatusCodes.Status403Forbidden);
        hooks.MapGet("/{id:guid}", GetAsync).Produces<WebhookView>().Produces(StatusCodes.Status404NotFound);
        Issues(hooks.MapPost(string.Empty, CreateAsync)).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status422UnprocessableEntity);
        Issues(hooks.MapPost("/{id:guid}/rotate", RotateAsync)).Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound);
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

    /// <summary>The group keys this key may hand out, sealed to the agent.</summary>
    private static async Task<IResult> KeysAsync(ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        var manager = caller.Credential;
        var granted = CredentialScopes.GrantGroups(manager.Scopes);
        await using var context = contexts.For(manager.UserId);
        if (await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return Results.Ok(new ApiManagementKeys(manager.UserId, manager.Id, manager.KeyEpoch, [], AwaitsPhone: true));
        }

        var wraps = await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == manager.Id && granted.Contains(w.Group!.Value))
            .OrderBy(w => w.Group).ThenBy(w => w.GroupEpoch)
            .ToListAsync(cancellationToken);
        return Results.Ok(new ApiManagementKeys(
            manager.UserId,
            manager.Id,
            manager.KeyEpoch,
            [.. wraps.Select(w => new AgentWrap(w.Id, TypeGroupNames.NameOf(w.Group!.Value), w.GroupEpoch!.Value, w.Nonce, w.Ciphertext))],
            AwaitsPhone: false));
    }

    /// <summary>
    /// Makes a webhook for some of the key's groups. The answer holds its signing secret, once. On a phone-keyed account
    /// it is made with no wraps (any given answer <c>409 phone_keys</c>) and waits paused until the phone approves it.
    /// </summary>
    private static async Task<IResult> CreateAsync(
        ApiWebhookCreate body, ApiCaller caller, BoundContextFactory contexts, WebhookIssuer issuer, CancellationToken cancellationToken)
    {
        if (!MayManage(caller))
        {
            return Forbidden();
        }

        // The owner confirmed location and device data, if any, when making the management key.
        var forPhone = await IsPhoneKeyedAsync(caller, contexts, cancellationToken);
        if (forPhone && body.Wraps is { Count: > 0 })
        {
            return PhoneKeysRefusal.Result();
        }

        // Under phone keys nothing is bound to the credential's id yet, so the server picks it; a given one is ignored.
        IWebhookKeySource? source = forPhone
            ? new PhoneApprovalKeySource(caller.Credential.Id)
            : Source(caller, body.CredentialId, body.Wraps);
        if (WebhookEndpoints.Spec(new WebhookRequest(body.Name, body.Url, body.PublicKey, body.Groups, body.ExpiresInDays, body.Groups, body.LocationEvents, body.CollectMinutes)) is not { } spec
            || source is null)
        {
            return Results.BadRequest();
        }

        if (!MayGrant(caller, spec.Groups))
        {
            return Forbidden();
        }

        var (outcome, issued) = await issuer.IssueAsync(caller.Credential.UserId, source, spec, existing: null, cancellationToken);
        return WebhookEndpoints.Answer(outcome, issued, forPhone);
    }

    private static async Task<bool> IsPhoneKeyedAsync(ApiCaller caller, BoundContextFactory contexts, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(caller.Credential.UserId);
        return await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken);
    }

    /// <summary>Makes a new signing secret, which the answer holds, once; can change the receiver key and the groups too.</summary>
    private static async Task<IResult> RotateAsync(
        Guid id, ApiWebhookReissue body, ApiCaller caller, BoundContextFactory contexts, WebhookGate gate, WebhookLifecycle webhooks, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(id, caller, contexts, gate, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // A new secret needs new wraps, which only the phone can make: as on the web (PR 12a).
        if (await IsPhoneKeyedAsync(caller, contexts, cancellationToken))
        {
            return PhoneKeysRefusal.Result();
        }

        // The wraps are sealed to one public key, so it is always named.
        if (!ClientPublicKey.TryParse(body.PublicKey, out var publicKey) || Source(caller, body.CredentialId, body.Wraps) is not { } source)
        {
            return Results.BadRequest();
        }

        SortedSet<TypeGroup>? groups = null;
        foreach (var name in body.Groups ?? [])
        {
            if (!TypeGroupNames.TryParse(name, out var group))
            {
                return Results.BadRequest();
            }

            (groups ??= []).Add(group);
        }

        if (groups is not null && !MayGrant(caller, groups))
        {
            return Forbidden();
        }

        var (outcome, issued) = await webhooks.RotateAsync(
            caller.Credential.UserId, source, id, publicKey, groups is null ? null : [.. groups], cancellationToken);
        return WebhookEndpoints.Answer(outcome, issued);
    }

    private static AgentKeySource? Source(ApiCaller caller, Guid credentialId, IReadOnlyList<AgentWrap>? wraps) =>
        credentialId != Guid.Empty && wraps is { Count: > 0 and <= AgentKeySource.MaxWraps } ? new AgentKeySource(caller.Credential, credentialId, wraps) : null;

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

        // A routine deletion needs no session; deleting one as leaked is the owner's alone.
        var outcome = await webhooks.DeleteAsync(caller.Credential.UserId, Guid.Empty, id, asLeaked: false, cancellationToken);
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
