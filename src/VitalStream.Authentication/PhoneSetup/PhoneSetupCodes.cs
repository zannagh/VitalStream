// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// Setup codes: 128 random bits, single use, valid for <see cref="PhoneSetupPolicy.CodeLifetime"/>, stored as a hash and
/// owned by the account, which must have given its consent first. Each new code ends the older unused ones, so only the
/// QR shown last works. Only a session with a passkey sign-in at most 10 minutes old may ask for one (the endpoint checks
/// that), and only for an account that waits for its first phone (<see cref="PhoneSetupAccount"/>).
/// </summary>
public sealed class PhoneSetupCodes(BoundContextFactory contexts, ManifestAnchors anchors, TokenHashes hashes, OneTimeTokenIntegrity tokenRows, TimeProvider time)
{
    /// <summary>A new code, or null when the account does not wait for its first phone.</summary>
    public async Task<IssuedSetupCode?> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(() => AttemptAsync(userId, cancellationToken));
    }

    private async Task<IssuedSetupCode?> AttemptAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Held until the commit, so a phone enrolling meanwhile sees either the old codes or the new one, never both live.
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (!PhoneSetupAccount.Waits(user, anchors) || user.ConsentVersion is null)
        {
            return null;
        }

        await context.OneTimeTokens
            .Where(t => t.Purpose == TokenPurpose.PhoneSetup && t.UsedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken);

        var code = RandomNumberGenerator.GetBytes(PhoneSetupPolicy.CodeBytes);
        var row = tokenRows.Issue(hashes.Code(Base64Url.EncodeToString(code)), TokenPurpose.PhoneSetup, userId, now + PhoneSetupPolicy.CodeLifetime);
        context.OneTimeTokens.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new IssuedSetupCode(code, row.ExpiresAt);
    }
}
