// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The checks a write passes under the account lock before it is planned: the anchor vouches for the server's keys at the
/// credential's epoch (not on a phone-keyed account, where the write grant does), and the credential's daily budget and
/// pending caps have room.
/// </summary>
public sealed class WriteBudget(ManifestAnchors anchors, TimeProvider time)
{
    public override string ToString() => nameof(WriteBudget);

    // The manifest anchor (outside Postgres) must vouch for the account's keys at the credential's epoch, and the
    // credential's daily budget and its pending caps must have room.
    public async Task<WriteOutcome?> RefusalAsync(
        VitalStreamDbContext context, ApiCredential credential, WriteTier? tier, bool phoneKeyed, CancellationToken cancellationToken)
    {
        if (phoneKeyed)
        {
            return await BudgetRefusalAsync(context, credential, tier, cancellationToken);
        }

        var manifest = await context.Users.Select(u => u.Manifest).SingleAsync(cancellationToken);
        var anchor = manifest is null ? null : anchors.Check(credential.UserId, manifest);
        if (anchor is null)
        {
            return WriteOutcome.Unanchored;
        }

        if (anchor.KeyEpoch != credential.KeyEpoch)
        {
            return WriteOutcome.Forbidden;
        }

        return await BudgetRefusalAsync(context, credential, tier, cancellationToken);
    }

    private async Task<WriteOutcome?> BudgetRefusalAsync(
        VitalStreamDbContext context, ApiCredential credential, WriteTier? tier, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - TimeSpan.FromDays(1);
        var today = await context.WriteQueue.CountAsync(w => w.CredentialId == credential.Id && w.CreatedAt > since, cancellationToken);
        if (today >= WritePolicy.WritesPerDay)
        {
            return WriteOutcome.OverBudget;
        }

        return await WritePendingCaps.RefusalAsync(context, credential, tier, cancellationToken);
    }
}
