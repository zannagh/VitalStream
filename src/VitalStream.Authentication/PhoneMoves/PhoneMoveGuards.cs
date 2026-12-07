// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Manifest;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// What must hold at every step of a move (start, handoff, and again inside the switch's transaction under the account
/// lock, so nothing made in between survives the move): no write keys or management keys in force, which are made again
/// after the move (readers and webhook keys are paused instead, for the phone to re-approve); when a phone is named, it is
/// the account's only one; and no stored rows in a context group the server manifest does not list (context data off),
/// whose keys the phone would not get.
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
        var live = await context.ApiCredentials
            .Where(c => c.RevokedAt == null && c.ExpiresAt > now)
            .Select(c => new { c.Scopes, c.PublicKey })
            .ToListAsync(cancellationToken);
        if (live.Any(c => !CredentialScopes.IsReapprovable(c.Scopes, c.PublicKey)))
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
