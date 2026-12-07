// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// What must hold at every step of a move (start, handoff, and again inside the switch's transaction under the account
/// lock, so nothing made in between survives the move): no API keys, webhook keys, management keys or webhooks in force,
/// since their re-approval on the phone comes later; when a phone is named, it is the account's only one; and no stored
/// rows in a context group the server manifest does not list (context data off), whose keys the phone would not get.
/// </summary>
internal static class PhoneMoveGuards
{
    private static readonly TypeGroup[] ContextGroups = [TypeGroup.Location, TypeGroup.Device];

    public static async Task<PhoneMoveOutcome?> RefusalAsync(
        VitalStreamDbContext context,
        User user,
        Guid? deviceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (await context.ApiCredentials.AnyAsync(c => c.RevokedAt == null && c.ExpiresAt > now, cancellationToken)
            || await context.Webhooks.AnyAsync(cancellationToken))
        {
            return PhoneMoveOutcome.HasClients;
        }

        if (deviceId is { } phone)
        {
            var phones = await context.Devices
                .Where(d => d.RevokedAt == null && d.ExpiresAt > now)
                .Select(d => d.Id)
                .ToListAsync(cancellationToken);
            if (!phones.SequenceEqual([phone]))
            {
                return PhoneMoveOutcome.OtherDevices;
            }
        }

        var listed = ManifestSigner.Decode(user.Manifest!).Groups.Select(g => g.Group).ToHashSet(StringComparer.Ordinal);
        var unlisted = ContextGroups.Where(g => !listed.Contains(TypeGroupNames.NameOf(g))).ToList();
        return unlisted.Count > 0 && await context.Samples.AnyAsync(s => unlisted.Contains(s.Group), cancellationToken)
            ? PhoneMoveOutcome.ContextRows
            : null;
    }
}
