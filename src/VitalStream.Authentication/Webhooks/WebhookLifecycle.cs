// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>New secret, pause and resume of an existing webhook, and which location records it sends.</summary>
public sealed class WebhookLifecycle(BoundContextFactory contexts, WebhookIssuer issuer, WebhookGate gate, ManifestAnchors anchors)
{
    /// <summary>
    /// Gives the hook a new secret, and <paramref name="publicKey"/> as its receiver key if there is one, also after a full key change stopped it,
    /// for the same groups or for <paramref name="groups"/>. The same groups are never taken
    /// from the scopes text alone: the rows must pass their tags, and while the keys are current the groups must be ones
    /// its wraps cover.
    /// </summary>
    public async Task<(WebhookOutcome Outcome, IssuedWebhook? Issued)> RotateAsync(
        Guid userId, IWebhookKeySource source, Guid webhookId, byte[]? publicKey, IReadOnlyList<TypeGroup>? groups, CancellationToken cancellationToken)
    {
        Webhook? webhook;
        ApiCredential credential;
        List<TypeGroup> held;
        await using (var context = contexts.For(userId))
        {
            await DamagedRows.MarkAsync(context, userId, cancellationToken);
            webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
            if (webhook is null)
            {
                return (WebhookOutcome.NotFound, null);
            }

            credential = await context.ApiCredentials.AsNoTracking().SingleAsync(c => c.Id == webhook.CredentialId, cancellationToken);
            held = await GroupsAsync(context, credential, cancellationToken);
        }

        // A leaked management key knew the private key, so only a new public key, from the owner, gets the hook going again.
        var sameKey = publicKey is null || publicKey.AsSpan().SequenceEqual(credential.PublicKey);
        var standing = gate.Check(webhook, credential);
        var replacesLeaked = standing == KeyStanding.Leaked && !sameKey && source.IssuedBy is null;
        if ((standing != KeyStanding.Sound && !replacesLeaked) || credential.PublicKey is null || held.Count == 0)
        {
            return (WebhookOutcome.Tampered, null);
        }

        // An expiry starts again with the same length.
        int? days = credential.ExpiresAt == WebhookPolicy.NoExpiry ? null : (int)Math.Ceiling((credential.ExpiresAt - credential.CreatedAt).TotalDays);
        var spec = new WebhookSpec(credential.Name, webhook.Url, publicKey ?? credential.PublicKey, groups ?? held, days)
        {
            PublicKeyFrom = sameKey ? credential.PublicKeyFrom : source.IssuedBy,
        };
        return await issuer.IssueAsync(userId, source, spec, webhook, cancellationToken);
    }

    /// <summary>
    /// The owner pauses the hook (cancelling what was asked for) or lets it deliver again, from where it stopped. A pause only takes away, so it is never
    /// refused; running again is, unless the rows are to be believed. The pause
    /// is anchored outside Postgres, so nobody who can only write the database undoes it.
    /// </summary>
    public async Task<PauseOutcome> SetPausedAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        if (await RefusalAsync(userId, webhookId, paused, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (paused)
        {
            anchors.PauseWebhook(userId, webhookId);
        }
        else
        {
            anchors.ResumeWebhook(userId, webhookId);
        }

        return await ChangeStateAsync(userId, webhookId, paused, cancellationToken);
    }

    /// <summary>
    /// As <see cref="SetPausedAsync"/>, but through a management key, which does not undo the owner's pause.
    /// </summary>
    public async Task<PauseOutcome> SetPausedByKeyAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        if (!paused && anchors.IsWebhookPaused(userId, webhookId))
        {
            return PauseOutcome.Refused;
        }

        return await RefusalAsync(userId, webhookId, paused, cancellationToken) ?? await ChangeStateAsync(userId, webhookId, paused, cancellationToken);
    }

    /// <summary>
    /// Sets which location records the hook sends, forward only (<see cref="WebhookLocationEvents"/>). Null when the choice
    /// does not fit: nothing or anything unknown chosen, a collect window it cannot have, or a hook without the location
    /// group. Adding a type needs <paramref name="mayWiden"/> (the owner's recent passphrase); else it is refused.
    /// </summary>
    public async Task<PauseOutcome?> SetLocationEventsAsync(
        Guid userId, Guid webhookId, IReadOnlyList<string?>? names, int collectMinutes, bool mayWiden, CancellationToken cancellationToken)
    {
        if (names is null || WebhookLocationEvents.Parse(names) is not { } chosen || !WebhookLocationEvents.CollectFits(chosen, collectMinutes))
        {
            return null;
        }

        await using var context = contexts.For(userId);
        var webhook = await context.Webhooks.SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
        if (webhook is null)
        {
            return PauseOutcome.NotFound;
        }

        var scopes = await context.ApiCredentials.Where(c => c.Id == webhook.CredentialId).Select(c => c.Scopes).SingleOrDefaultAsync(cancellationToken);
        if (scopes is null || !CredentialScopes.HookGroups(scopes).Contains(TypeGroup.Location))
        {
            return null;
        }

        if (!mayWiden && WebhookLocationEvents.Widens(webhook, chosen))
        {
            return PauseOutcome.Refused;
        }

        WebhookLocationEvents.Apply(webhook, chosen, collectMinutes, await SampleQueries.NewestChangeAsync(context, cancellationToken));
        await context.SaveChangesAsync(cancellationToken);
        return PauseOutcome.Done;
    }

    /// <summary>What may be believed about the hook's rows; null when there is no such hook.</summary>
    public static async Task<KeyStanding?> StandingAsync(VitalStreamDbContext context, WebhookGate gate, Guid webhookId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(gate);
        await DamagedRows.MarkAsync(context, context.CurrentUserId!.Value, cancellationToken);
        var webhook = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
        if (webhook is null)
        {
            return null;
        }

        var credential = await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == webhook.CredentialId, cancellationToken);
        return credential is null ? KeyStanding.Tampered : gate.Check(webhook, credential);
    }

    private static async Task<List<TypeGroup>> GroupsAsync(VitalStreamDbContext context, ApiCredential credential, CancellationToken cancellationToken)
    {
        var groups = CredentialScopes.HookGroups(credential.Scopes).Order().ToList();
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        if (credential.KeyEpoch != epoch)
        {
            return groups;
        }

        var wrapped = await context.KeyWraps.AsNoTracking()
            .Where(w => w.CredentialId == credential.Id && w.Group != null)
            .Select(w => w.Group!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. groups.Intersect(wrapped)];
    }

    // Null when the hook may be paused or resumed: pausing only takes away, resuming needs rows that are to be believed.
    private async Task<PauseOutcome?> RefusalAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);

        // Paused by the move to phone keys: it holds no keys until the phone re-approves it, so nobody else resumes it.
        if (!paused && await context.Webhooks.Where(h => h.Id == webhookId)
                .AnyAsync(h => context.ApiCredentials.Any(c => c.Id == h.CredentialId && c.PausedAt != null), cancellationToken))
        {
            return PauseOutcome.Refused;
        }

        return await StandingAsync(context, gate, webhookId, cancellationToken) switch
        {
            null => PauseOutcome.NotFound,
            KeyStanding.Sound => null,
            _ => paused ? null : PauseOutcome.Refused,
        };
    }

    private async Task<PauseOutcome> ChangeStateAsync(Guid userId, Guid webhookId, bool paused, CancellationToken cancellationToken)
    {
        var state = paused ? WebhookState.Paused : WebhookState.Active;
        await using var context = contexts.For(userId);
        var found = await context.Webhooks.Where(h => h.Id == webhookId).ExecuteUpdateAsync(
            u => u.SetProperty(h => h.State, state)
                .SetProperty(h => h.ConsecutiveFailures, 0)
                .SetProperty(h => h.NextAttemptAt, (DateTimeOffset?)null),
            cancellationToken) > 0;
        if (found && paused)
        {
            await WebhookResults.CancelAsync(context, webhookId, manualOnly: true, cancellationToken);
        }

        return found ? PauseOutcome.Done : PauseOutcome.NotFound;
    }
}
