// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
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

    /// <summary>The switch as the account's row says now.</summary>
    public static async Task<ContextSwitchState> ReadAsync(VitalStreamDbContext context, ManifestAnchors anchors, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var account = await context.Users.Select(u => new { u.ContextDataEnabled, u.Manifest }).SingleAsync(cancellationToken);
        return Of(anchors, userId, account.ContextDataEnabled, account.Manifest);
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
