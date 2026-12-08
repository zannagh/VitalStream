// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Stores a new kit in the intake's transaction, at once (with proof of the current code) or after its wait: the phone keeps
/// its place, the epoch must be new, the seals must fit; the recovery seals of earlier epochs go, so the old kit's code
/// opens nothing the server keeps, and a waiting new kit ends with it.
/// </summary>
public static class KitSeals
{
    public static async Task<bool> StoreAsync(
        VitalStreamDbContext context, Guid userId, Guid deviceId, PhoneManifestPin pin, KitRenewalRequest request, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(request);
        if (pin.Phone.PhoneId != deviceId
            || await context.PhoneKeySeals.AnyAsync(s => s.KeyEpoch == pin.KeyEpoch, cancellationToken)
            || PhoneMoveSeals.Rows(userId, PhoneMoveSeals.KeysOf(pin), request.Seals, request.Recovery) is not { } rows)
        {
            return false;
        }

        await context.PhoneKeySeals.Where(s => s.IsRecovery && s.KeyEpoch < pin.KeyEpoch).ExecuteDeleteAsync(cancellationToken);
        await context.PhoneKitRenewals.ExecuteDeleteAsync(cancellationToken);
        context.PhoneKeySeals.AddRange(rows);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.RecoveryKitRenewed, now, deviceId: deviceId));
        return true;
    }
}
