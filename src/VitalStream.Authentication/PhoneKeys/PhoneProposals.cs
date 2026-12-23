// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>
/// Ends the anchor's proposals whose commit never took effect (a crash before it, or one that failed while the database could
/// not be asked), so nobody can complete them later by writing their rows. Call under the account's lock: every commit on its
/// way holds it, so by then the database shows a manifest that took effect, and reading the head makes that the committed one
/// first. Without a head the anchor vouches for, nothing is ended: the proposal might be the one that took effect.
/// </summary>
internal static class PhoneProposals
{
    /// <summary>The account's vouched head, with nothing proposed beside it any more; null, changing nothing, without one.</summary>
    public static async Task<PhoneManifestHead?> EndAsync(
        VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, CancellationToken cancellationToken)
    {
        var storedPin = await context.Users.AsNoTracking().Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        if (!vouched || head is null)
        {
            return null;
        }

        anchors.EndPhoneProposals(userId);
        return head;
    }
}
