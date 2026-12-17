// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Context;

/// <summary>
/// The one check of the context data switch, for uploads, webhooks and API reads. The web flag has no say: the newest
/// phone manifest the anchor vouches for decides.
/// </summary>
public static class ContextSwitch
{
    public static bool IsContextGroup(TypeGroup group) => group is TypeGroup.Location or TypeGroup.Device;

    /// <summary>
    /// The switch as the account says now: on when the newest phone manifest the anchor vouches for lists every context
    /// group, off when it does not, and unvouched when there is none. An account that does not read as phone-keyed (a
    /// server manifest still stored, say) reads unvouched, so its context data neither goes out nor is passed over for
    /// good. Uploads, API reads and webhooks all ask here.
    /// </summary>
    public static async Task<ContextSwitchState> ReadAsync(VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var account = await context.Users.Select(u => new { u.Manifest, u.KeyAuthority, u.PhonePin }).SingleAsync(cancellationToken);
        if (account.KeyAuthority != KeyAuthority.Phone || account.Manifest is not null)
        {
            return ContextSwitchState.Unvouched;
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, account.PhonePin, cancellationToken);
        if (!vouched || head is null)
        {
            return ContextSwitchState.Unvouched;
        }

        return ContextData.Groups.All(g => head.Pin.Listed.Any(l => l.Group == g)) ? ContextSwitchState.On : ContextSwitchState.Off;
    }
}
