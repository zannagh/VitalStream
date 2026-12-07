// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Readers and webhooks at the move to phone keys: their wraps held the server's group keys and go with the move, so each
/// credential is paused until the phone re-approves it. A webhook stops sending and keeps its place, so a re-approval
/// within <see cref="QueueFor"/> misses nothing; one left longer is stopped (docs/phone-keys.md).
/// </summary>
public static class PhoneMovePause
{
    /// <summary>How long a paused webhook keeps its place for a re-approval.</summary>
    public static readonly TimeSpan QueueFor = TimeSpan.FromDays(7);

    /// <summary>Pauses every credential of the account not revoked, and every webhook not stopped. In the switch's transaction.</summary>
    public static async Task PauseClientsAsync(VitalStreamDbContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.ApiCredentials
            .Where(c => c.RevokedAt == null && c.PausedAt == null)
            .ExecuteUpdateAsync(
                u => u.SetProperty(c => c.PausedAt, now).SetProperty(c => c.PauseReason, CredentialPause.Move),
                cancellationToken);
        await context.Webhooks
            .Where(h => h.State != WebhookState.Stopped)
            .ExecuteUpdateAsync(
                u => u.SetProperty(h => h.State, WebhookState.Paused)
                    .SetProperty(h => h.NextAttemptAt, (DateTimeOffset?)null),
                cancellationToken);
    }

    /// <summary>
    /// After a new phone manifest: every credential whose grant it no longer lists, or lists for an earlier key epoch, reads
    /// nothing any more, so it is paused for the phone to re-approve, with its webhook, and the 7 days start, as at the move.
    /// The reason says which: <see cref="CredentialPause.KeyChange"/> or <see cref="CredentialPause.EndedByPhone"/>. In the
    /// intake's transaction.
    /// </summary>
    public static async Task PauseEndedGrantsAsync(VitalStreamDbContext context, PhoneManifestPin pin, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pin);
        var grants = await context.CredentialGrants.Select(g => new { g.Id, g.CredentialId, g.KeyEpoch, g.Signed }).ToListAsync(cancellationToken);
        var outdated = grants.Where(g => g.KeyEpoch < pin.KeyEpoch).Select(g => g.CredentialId).ToList();
        var dropped = grants
            .Where(g => g.KeyEpoch >= pin.KeyEpoch && !pin.Grants.Any(l => l.GrantId == g.Id && l.Hash.AsSpan().SequenceEqual(SHA256.HashData(g.Signed))))
            .Select(g => g.CredentialId)
            .ToList();
        await PauseAsync(context, outdated, CredentialPause.KeyChange, now, cancellationToken);
        await PauseAsync(context, dropped, CredentialPause.EndedByPhone, now, cancellationToken);
    }

    /// <summary>
    /// Stops every webhook whose key the move paused more than <see cref="QueueFor"/> ago and the phone has not re-approved,
    /// with a notice; its waiting deliveries go. Across accounts, from the webhook worker's hourly sweep.
    /// </summary>
    public static async Task StopOverdueAsync(BoundContextFactory contexts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        var cutoff = now - QueueFor;
        List<(Guid UserId, Guid Id, Guid CredentialId)> overdue;
        await using (var all = contexts.For(null))
        {
            var rows = await all.Webhooks.IgnoreQueryFilters()
                .Where(h => h.State != WebhookState.Stopped && all.ApiCredentials.IgnoreQueryFilters()
                    .Any(c => c.Id == h.CredentialId && c.PausedAt != null && c.PausedAt <= cutoff))
                .Select(h => new { h.UserId, h.Id, h.CredentialId })
                .ToListAsync(cancellationToken);
            overdue = [.. rows.Select(r => (r.UserId, r.Id, r.CredentialId))];
        }

        foreach (var (userId, id, credentialId) in overdue)
        {
            await using var context = contexts.For(userId);

            // Checked again here: a re-approval since the query above lifted the pause.
            var stopped = await context.Webhooks
                .Where(h => h.Id == id && h.State != WebhookState.Stopped && context.ApiCredentials
                    .Any(c => c.Id == h.CredentialId && c.PausedAt != null && c.PausedAt <= cutoff))
                .ExecuteUpdateAsync(u => u.SetProperty(h => h.State, WebhookState.Stopped), cancellationToken);
            if (stopped == 0)
            {
                continue;
            }

            await context.WebhookDeliveries.Where(d => d.WebhookId == id && d.Status == WebhookDeliveryStatus.Pending)
                .ExecuteDeleteAsync(cancellationToken);
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.WebhookStopped, now, credentialId: credentialId));
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task PauseAsync(
        VitalStreamDbContext context, List<Guid> credentials, CredentialPause reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (credentials.Count == 0)
        {
            return;
        }

        await context.ApiCredentials
            .Where(c => credentials.Contains(c.Id) && c.RevokedAt == null && c.PausedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.PausedAt, now).SetProperty(c => c.PauseReason, reason), cancellationToken);
        await context.Webhooks
            .Where(h => credentials.Contains(h.CredentialId) && (h.State == WebhookState.Active || h.State == WebhookState.Failing))
            .ExecuteUpdateAsync(
                u => u.SetProperty(h => h.State, WebhookState.Paused).SetProperty(h => h.NextAttemptAt, (DateTimeOffset?)null),
                cancellationToken);
    }
}
