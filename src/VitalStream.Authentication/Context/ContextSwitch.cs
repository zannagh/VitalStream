// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Context;

/// <summary>
/// The one check of the context data switch, for uploads, webhooks and API reads. The database flag alone cannot turn it
/// on: the manifest stored for the account must be the anchored one and list both context groups. A flag that is off is
/// believed at once, since off is the safe side.
/// </summary>
public static class ContextSwitch
{
    public static bool IsContextGroup(TypeGroup group) => group is TypeGroup.Location or TypeGroup.Device;

    /// <summary>
    /// The switch as the account says now. On an account whose phone holds the keys the web flag has no say: the newest
    /// phone manifest the anchor vouches for decides, on when it lists every context group, and unvouched when there is
    /// none. Uploads, API reads and webhooks all ask here.
    /// </summary>
    public static async Task<ContextSwitchState> ReadAsync(VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var account = await context.Users.Select(u => new { u.ContextDataEnabled, u.Manifest, u.KeyAuthority, u.PhonePin }).SingleAsync(cancellationToken);
        if (account.KeyAuthority != KeyAuthority.Phone || account.Manifest is not null)
        {
            return Of(anchors, userId, account.ContextDataEnabled, account.Manifest);
        }

        var (vouched, head) = await PhoneManifestHeads.ReadAsync(context, anchors, userId, account.PhonePin, cancellationToken);
        if (!vouched || head is null)
        {
            return ContextSwitchState.Unvouched;
        }

        return ContextData.Groups.All(g => head.Pin.Listed.Any(l => l.Group == g)) ? ContextSwitchState.On : ContextSwitchState.Off;
    }

    /// <summary>The switch for a flag and a stored manifest already read.</summary>
    public static ContextSwitchState Of(ManifestAnchors anchors, Guid userId, bool enabled, byte[]? manifest)
    {
        ArgumentNullException.ThrowIfNull(anchors);
        if (!enabled)
        {
            return ContextSwitchState.Off;
        }

        if ((manifest is null ? null : anchors.Check(userId, manifest)) is not { } anchor)
        {
            return ContextSwitchState.Unvouched;
        }

        return ContextData.Groups.All(anchor.GroupEpochs.ContainsKey) ? ContextSwitchState.On : ContextSwitchState.Off;
    }
}
