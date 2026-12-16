// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Linked Apple accounts. An Apple user is found by its user identifier (<c>sub</c>) only, never by email: an
/// address can be shared, changed, recycled or relayed, and matching on it would hand an account to whoever controls
/// an address. Each identifier links to one account, each account has at most one, and a link is never moved.
/// </summary>
public sealed class AppleAccounts(BoundContextFactory contexts, AppleAccountIntegrity integrity, ManifestAnchors anchors)
{
    /// <summary>
    /// The account <paramref name="subject"/> is linked to, or null; also null for a link whose integrity tag does not
    /// hold (added or moved in the database). A read across users: nobody is signed in yet.
    /// </summary>
    public async Task<Guid?> FindUserAsync(string subject, CancellationToken cancellationToken) =>
        (await FindVerifiedLinkAsync(subject, cancellationToken))?.UserId;

    /// <summary>The link of <paramref name="subject"/>, or null; also null when its integrity tag does not hold.</summary>
    public async Task<AppleAccount?> FindVerifiedLinkAsync(string subject, CancellationToken cancellationToken)
    {
        var link = await FindLinkAsync(subject, cancellationToken);
        return link is not null && integrity.Verify(link) && !anchors.IsDeleted(link.UserId) ? link : null;
    }

    /// <summary>The account's linked Apple account, or null.</summary>
    public async Task<AppleAccount?> ForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.AppleAccounts.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<AppleAccount?> FindLinkAsync(string subject, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(null);
        return await context.AppleAccounts.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(a => a.Subject == subject, cancellationToken);
    }
}
