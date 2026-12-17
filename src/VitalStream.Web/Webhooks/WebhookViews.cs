// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Web.Credentials;

namespace VitalStream.Web.Webhooks;

/// <summary>The account's webhooks as they are shown.</summary>
public static class WebhookViews
{
    public static async Task<IReadOnlyList<WebhookView>> ListAsync(VitalStreamDbContext context, WebhookGate gate, TimeProvider time, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(time);
        await DamagedRows.MarkAsync(context, context.CurrentUserId!.Value, cancellationToken);
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        var rows = await context.Webhooks.AsNoTracking()
            .Join(context.ApiCredentials.AsNoTracking(), h => h.CredentialId, c => c.Id, (h, c) => new
            {
                Webhook = h,
                Credential = c,
                Creator = context.ApiCredentials.Where(k => k.Id == h.CreatedBy).Select(k => k.Name).FirstOrDefault(),
            })
            .OrderBy(r => r.Webhook.CreatedAt)
            .ToListAsync(cancellationToken);
        var switched = await gate.ContextStateAsync(context, context.CurrentUserId!.Value, cancellationToken);
        var phoneKeyed = await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken);
        return [.. rows.Select(r => Waiting(switched, phoneKeyed, r.Credential, Located(r.Webhook, r.Credential, new WebhookView(
            r.Webhook.Id,
            r.Credential.Name,
            r.Webhook.Url,
            r.Credential.PublicKey,
            [.. CredentialScopes.HookGroups(r.Credential.Scopes).Order().Select(TypeGroupNames.NameOf)],
            r.Creator,
            State(r.Webhook, r.Credential, gate, epoch, time.GetUtcNow()),
            r.Webhook.ConsecutiveFailures,
            r.Webhook.CreatedAt,
            r.Webhook.LastSuccessAt,
            Expiry(r.Credential.ExpiresAt)) with
        {
            PausedAt = r.Credential.PausedAt,
            PausedFor = CredentialView.NameOf(r.Credential.PauseReason),
        })))];
    }

    /// <summary>The expiry to show: null for a webhook that does not expire.</summary>
    public static DateTimeOffset? Expiry(DateTimeOffset stored) => stored == WebhookPolicy.NoExpiry ? null : stored;

    // Why an active hook sends no records, when the server knows.
    private static WebhookView Waiting(ContextSwitchState switched, bool phoneKeyed, ApiCredential credential, WebhookView view) =>
        view.State == "active" && WebhookGate.WaitsForContext(switched, credential, phoneKeyed)
            ? view with { WaitingFor = WebhookView.ContextUnconfirmed }
            : view;

    // The location choice, for a hook that sends the location group.
    private static WebhookView Located(Webhook webhook, ApiCredential credential, WebhookView view) =>
        CredentialScopes.HookGroups(credential.Scopes).Contains(TypeGroup.Location)
            ? view with { LocationEvents = WebhookLocationEvents.Of(webhook), CollectMinutes = webhook.CollectMinutes }
            : view;

    private static string State(Webhook webhook, ApiCredential credential, WebhookGate gate, int epoch, DateTimeOffset now)
    {
        if (!gate.IsAuthentic(webhook, credential))
        {
            return "tampered";
        }

        if (credential.RevokedAt is not null || credential.KeyEpoch != epoch)
        {
            return "stopped";
        }

        if (credential.ExpiresAt <= now)
        {
            return "expired";
        }

        if (!gate.Allows(webhook, credential, epoch))
        {
            return "stopped";
        }

        return gate.IsPausedByOwner(webhook) ? "paused" : webhook.State.ToString().ToLowerInvariant();
    }
}
