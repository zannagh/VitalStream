// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The second half of a takeover (a recovery or a move to a new phone), after its commit: once the anchor's committed head
/// names the account's recovery device, the device grant file makes it an ordinary phone and forgets every other phone, in
/// one write. A takeover that did not commit changes no grant, and one interrupted after its commit is finished whenever this
/// is asked next: by a request of any of the account's phones, by a retry, or by the worker's pass. Until then the old phone
/// is unpaired by its row and the new one has a recovery device's rights only. The anchor holds the phone itself, so nothing
/// in the database is needed or can hinder it, except in one case: the server stopped between the commit and the anchor's
/// confirmation, when only the head in the database says whether the proposal took effect (<see cref="IsUnclearAsync"/>).
/// The database alone promotes nobody. Repeat-safe.
/// </summary>
public sealed class TakeoverSettlement(BoundContextFactory contexts, ManifestAnchors anchors, DeviceGrants grants)
{
    /// <summary>
    /// The account's anchored head when <paramref name="deviceId"/> is its phone and its grant is (now) an ordinary phone's;
    /// null otherwise (nothing changed).
    /// </summary>
    public async Task<PhoneAnchor?> SettleAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        var head = anchors.PhoneHeadOf(userId);
        if (head?.PhoneId != deviceId && (head?.PhoneId is null || anchors.HoldsOpenTakeover(userId)))
        {
            await IsVouchedAsync(userId, cancellationToken);
            head = anchors.PhoneHeadOf(userId);
        }

        return head?.PhoneId == deviceId && grants.MakeOnlyPhone(deviceId, userId) ? head : null;
    }

    /// <summary>
    /// Whether a takeover may have committed and nobody can say: one is proposed, and the anchor does not vouch for what the
    /// database holds. Then the old phone must get nothing, but must not be told that it was unpaired either.
    /// </summary>
    public async Task<bool> IsUnclearAsync(Guid userId, CancellationToken cancellationToken) =>
        anchors.HoldsOpenTakeover(userId) && !await IsVouchedAsync(userId, cancellationToken);

    public override string ToString() => nameof(TakeoverSettlement);

    // Read once more before saying no: a takeover may commit between reading the pin and reading its manifest.
    private async Task<bool> IsVouchedAsync(Guid userId, CancellationToken cancellationToken) =>
        await ReadVouchedAsync(userId, cancellationToken) || await ReadVouchedAsync(userId, cancellationToken);

    // Reading the head also makes a proposal that took effect the committed one, with its phone.
    private async Task<bool> ReadVouchedAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var storedPin = await context.Users.AsNoTracking().Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken);
        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, storedPin, cancellationToken);
        return vouched && head is not null;
    }
}
