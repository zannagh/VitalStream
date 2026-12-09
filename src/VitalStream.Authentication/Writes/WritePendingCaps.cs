// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>How many of a credential's writes may wait for the phone at once.</summary>
internal static class WritePendingCaps
{
    // At most MaxPending writes of the credential wait for the phone at once, and MaxPendingRestricted of restricted types.
    public static async Task<WriteOutcome?> RefusalAsync(VitalStreamDbContext context, ApiCredential credential, WriteTier? tier, CancellationToken cancellationToken)
    {
        var waiting = context.WriteQueue.Where(w => w.CredentialId == credential.Id && (w.Status == WriteStatus.Pending || w.Status == WriteStatus.Leased));
        if (await waiting.CountAsync(cancellationToken) >= WritePolicy.MaxPending
            || (tier == WriteTier.Restricted && await waiting.CountAsync(w => w.Tier == WriteTier.Restricted, cancellationToken) >= WritePolicy.MaxPendingRestricted))
        {
            return WriteOutcome.TooManyPending;
        }

        return null;
    }
}
