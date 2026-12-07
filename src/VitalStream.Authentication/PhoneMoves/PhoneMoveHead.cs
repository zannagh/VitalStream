// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Whether a move finished for the phone that asks: when the reply to its change 2 was lost, or the server restarted, the
/// phone asks for the account's newest phone manifest and confirms its own change 2 if that is it. Answers only the phone
/// the account's keys moved to, and only a head the anchor vouches for.
/// </summary>
public sealed class PhoneMoveHead(BoundContextFactory contexts, ManifestAnchors anchors)
{
    public async Task<PhoneAnchor?> FindAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is not { KeyAuthority: KeyAuthority.Phone, PhonePin: { } encodedPin }
            || PhoneManifestPinCodec.Decode(encodedPin).Phone.PhoneId != deviceId)
        {
            return null;
        }

        var head = await context.PhoneManifests.AsNoTracking()
            .OrderByDescending(m => m.Counter)
            .FirstOrDefaultAsync(cancellationToken);
        if (head is null)
        {
            return null;
        }

        var anchor = new PhoneAnchor(head.Counter, head.Hash, SHA256.HashData(encodedPin));
        return anchors.CheckPhone(userId, anchor) ? anchor : null;
    }
}
