// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Context;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Which stored context records (the location and device groups) a hook may carry, by <see cref="ContextSwitch"/>. While
/// it is on they go; while it is off a range looked at is passed over for good: the hook's
/// <see cref="Webhook.ContextSkippedThrough"/> (under the row tag) moves past it, so neither turning it on again, a retry
/// nor a resync sends those records later. While it is not vouched for, a hook that carries a context group waits.
/// Deletions are tombstones without data and always go.
/// </summary>
internal readonly record struct WebhookContextCut(ContextSwitchState State, long SkippedThrough)
{
    public bool On => State == ContextSwitchState.On;

    /// <summary>Stored records of <paramref name="group"/> count only after this change number; null when nothing is cut.</summary>
    public long? StoredAfter(TypeGroup group) => !ContextSwitch.IsContextGroup(group) ? null : On ? SkippedThrough : long.MaxValue;

    /// <summary>Whether the hook must wait: the switch is not vouched for and the hook carries a context group.</summary>
    public bool Holds(ApiCredential credential) =>
        State == ContextSwitchState.Unvouched && CredentialScopes.HookGroups(credential.Scopes).Any(ContextSwitch.IsContextGroup);

    /// <summary>The cut as it is now, read again from the database; null when the hook is gone.</summary>
    public static async Task<WebhookContextCut?> ReadAsync(
        VitalStreamDbContext context,
        ManifestAnchors anchors,
        Guid userId,
        Guid webhookId,
        CancellationToken cancellationToken)
    {
        var skipped = await context.Webhooks.Where(h => h.Id == webhookId).Select(h => (long?)h.ContextSkippedThrough).SingleOrDefaultAsync(cancellationToken);
        return skipped is { } through ? new WebhookContextCut(await ContextSwitch.ReadAsync(context, anchors, userId, cancellationToken), through) : null;
    }

    /// <summary>
    /// While off, passes over the context records up to <paramref name="through"/> for good, tagging the row again, and
    /// returns the cut that holds then. Null when that cannot be done (the row is gone, not authentic, or changed
    /// meanwhile): nothing may go then.
    /// </summary>
    public async Task<WebhookContextCut?> SkipAsync(
        VitalStreamDbContext context,
        WebhookIntegrity integrity,
        Guid webhookId,
        long through,
        CancellationToken cancellationToken)
    {
        if (State != ContextSwitchState.Off || through <= SkippedThrough)
        {
            return this;
        }

        var row = await context.Webhooks.AsNoTracking().SingleOrDefaultAsync(h => h.Id == webhookId, cancellationToken);
        if (row is null || !integrity.Verify(row))
        {
            return null;
        }

        var (before, mac) = (row.ContextSkippedThrough, row.RowMac);
        if (before >= through)
        {
            return this with { SkippedThrough = before };
        }

        row.ContextSkippedThrough = through;
        var tag = integrity.Tag(row);
        var changed = await context.Webhooks.Where(h => h.Id == webhookId && h.ContextSkippedThrough == before && h.RowMac == mac)
            .ExecuteUpdateAsync(u => u.SetProperty(h => h.ContextSkippedThrough, through).SetProperty(h => h.RowMac, tag), cancellationToken);
        return changed == 1 ? this with { SkippedThrough = through } : null;
    }
}
