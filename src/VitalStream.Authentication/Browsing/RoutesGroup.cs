// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// Whether an account has the opt-in <c>routes</c> group: its anchored manifest lists it. A manifest that is missing
/// or not the anchored one counts as without it, the safe side. The context switch has no part in it: routes are
/// health data.
/// </summary>
public sealed class RoutesGroup(BoundContextFactory contexts, ManifestAnchors anchors)
{
    public const string Name = "routes";

    public async Task<bool> IsOnAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var manifest = await context.Users.AsNoTracking().Select(u => u.Manifest).SingleOrDefaultAsync(cancellationToken);
        return manifest is not null && anchors.Check(userId, manifest) is { } anchor && anchor.GroupEpochs.ContainsKey(Name);
    }
}
