// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The second half of a takeover (a recovery or a move to a new phone), after its commit: once the chain the anchor vouches
/// for pins the account's recovery device, the device grant file makes it an ordinary phone and forgets every other phone,
/// in one write. The committed pin decides, so a takeover that did not commit changes no grant, and one interrupted after its
/// commit is finished whenever this is asked next: by a request of any of the account's phones, by a retry, or by the worker's
/// pass. Until then the old phone is unpaired by its row and the new one has a recovery device's rights only. The database
/// alone promotes nobody: the anchor must hold the pin. Repeat-safe.
/// </summary>
public sealed class TakeoverSettlement(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants)
{
    /// <summary>
    /// The account's head when <paramref name="deviceId"/> is its pinned phone and its grant is (now) an ordinary phone's;
    /// null otherwise (nothing changed).
    /// </summary>
    public async Task<PhoneManifestHead?> SettleAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var storedPin = await context.Users.AsNoTracking().Where(PhoneKeyedAccount.Rule).Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken);
        if (storedPin is null)
        {
            return null;
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        return vouched && head is not null && head.Pin.Phone.PhoneId == deviceId && grants.MakeOnlyPhone(deviceId, userId) ? head : null;
    }

    public override string ToString() => nameof(TakeoverSettlement);
}
