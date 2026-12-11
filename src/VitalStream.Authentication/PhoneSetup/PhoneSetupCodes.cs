// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// Setup codes: 128 random bits, single use, valid for <see cref="PhoneSetupPolicy.CodeLifetime"/>, stored as a hash and
/// owned by the account, which must have given its consent first. Each new code ends the older unused ones, so only the
/// QR shown last works. Only a session with a passkey sign-in at most 10 minutes old may ask for one (the endpoint checks
/// that), and only for an account that waits for its first phone (<see cref="PhoneSetupAccount"/>).
/// </summary>
public sealed class PhoneSetupCodes(
    BoundContextFactory contexts,
    ManifestAnchors anchors,
    DeviceGrants grants,
    TokenHashes hashes,
    OneTimeTokenIntegrity tokenRows,
    TimeProvider time)
{
    /// <summary>
    /// A new code, or null when the account does not wait for its first phone or has not given the consent of
    /// <paramref name="consentVersion"/> (the current one). A phone that enrolled but did not finish within
    /// <see cref="PhoneSetupPolicy.StalePhoneAfter"/>, or one a reset left behind, is unpaired first and its grant dropped,
    /// so the owner can start again with another phone (docs/phone-keys.md, setup: resume).
    /// </summary>
    public async Task<IssuedSetupCode?> IssueAsync(Guid userId, string consentVersion, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(() => AttemptAsync(userId, consentVersion, cancellationToken));
    }

    private async Task<IssuedSetupCode?> AttemptAsync(Guid userId, string consentVersion, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // Held until the commit, so a phone enrolling meanwhile sees either the old codes or the new one, never both live.
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var user = await context.Users.AsNoTracking().SingleAsync(cancellationToken);
        if (!PhoneSetupAccount.InSetup(user, anchors) || user.ConsentVersion != consentVersion)
        {
            return null;
        }

        await ResumeAsync(context, user, now, cancellationToken);
        if (!PhoneSetupAccount.Waits(user, anchors))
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

    // Under the account lock. The grants go before the commit: a phone whose unpairing does not commit has no grant left.
    private async Task ResumeAsync(VitalStreamDbContext context, User user, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var phones = await context.Devices.AsNoTracking().Where(d => d.RevokedAt == null)
            .Select(d => new { d.Id, d.CreatedAt }).ToListAsync(cancellationToken);

        // A paired account without a live phone at all (it was unpaired or revoked) is stale too, or it would wait for good.
        var stale = user.AccountState switch
        {
            AccountState.PhonePaired => phones.All(p => p.CreatedAt + PhoneSetupPolicy.StalePhoneAfter <= now),
            AccountState.AwaitingPhone => phones.Count > 0,
            _ => false,
        };
        if (!stale)
        {
            return;
        }

        foreach (var phone in phones)
        {
            grants.Withdraw(phone.Id, user.Id);
            context.Notices.Add(NoticeRows.New(user.Id, NoticeKind.DeviceUnpaired, now, deviceId: phone.Id));
        }

        await context.Devices.Where(d => d.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, now), cancellationToken);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.AwaitingPhone).SetProperty(x => x.AccountStateSince, now), cancellationToken);
        user.AccountState = AccountState.AwaitingPhone;
        user.AccountStateSince = now;
    }
}
