// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Apple reported that the user stopped using Sign in with Apple for the app (<c>consent-revoked</c>): the Apple link is
/// removed, so Apple signs nobody in until the owner links it again (which is the new consent), the refresh token is
/// forgotten, and the account is signed out everywhere (its sessions end and their keys are dropped). The account, its
/// data, phones and API credentials stay: that consent covered signing in with Apple, not the health data. Nothing is
/// deleted.
/// </summary>
public sealed class AppleConsent(BoundContextFactory contexts, AppleRefreshTokens refreshTokens, KeyVault vault, TimeProvider time)
{
    public async Task RevokedAsync(AppleAccount link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(link);
        var userId = link.UserId;
        refreshTokens.Forget(userId);
        vault.LockUser(userId);
        await using var outer = contexts.For(userId);
        await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var removed = await context.AppleAccounts.Where(a => a.Id == link.Id).ExecuteDeleteAsync(cancellationToken);
            await context.Sessions.ExecuteDeleteAsync(cancellationToken);
            if (removed > 0)
            {
                context.Notices.Add(NoticeRows.New(userId, NoticeKind.AppleConsentRevoked, time.GetUtcNow()));
                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        });
        vault.LockUser(userId);
    }
}
