// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>
/// The check a write passes under the account lock before it is planned: the credential's daily budget and pending caps
/// have room. The write grant, not this, vouches for the keys (<see cref="ClientWriteCheck"/>).
/// </summary>
public sealed class WriteBudget(TimeProvider time)
{
    public override string ToString() => nameof(WriteBudget);

    /// <summary>The refusal, or null; call under the account lock.</summary>
    public async Task<WriteOutcome?> RefusalAsync(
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
