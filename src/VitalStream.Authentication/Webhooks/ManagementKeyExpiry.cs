// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// A management key that ran out takes the webhooks it made and the phone never approved with it, as revoking it does
/// (<see cref="CredentialRevocation.RevokeUnapprovedAsync"/>). Across accounts, from the webhook worker's hourly sweep;
/// meanwhile the phone's list leaves them out and a grant for one is refused.
/// </summary>
public static class ManagementKeyExpiry
{
    public static async Task SweepAsync(BoundContextFactory contexts, CredentialRevocation revocation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);
        ArgumentNullException.ThrowIfNull(revocation);
        List<(Guid UserId, Guid ManagerId)> ended;
        await using (var all = contexts.For(null))
        {
            var rows = await all.Webhooks.IgnoreQueryFilters()
                .Where(h => h.CreatedBy != null
                    && all.ApiCredentials.IgnoreQueryFilters().Any(c => c.Id == h.CredentialId && c.RevokedAt == null && c.PauseReason == CredentialPause.New)
                    && all.ApiCredentials.IgnoreQueryFilters().Any(m => m.Id == h.CreatedBy && (m.RevokedAt != null || m.ExpiresAt <= now)))
                .Select(h => new { h.UserId, ManagerId = h.CreatedBy!.Value })
                .Distinct()
                .ToListAsync(cancellationToken);
            ended = [.. rows.Select(r => (r.UserId, r.ManagerId))];
        }

        foreach (var (userId, managerId) in ended)
        {
            await revocation.RevokeUnapprovedAsync(userId, managerId, cancellationToken);
        }
    }
}
