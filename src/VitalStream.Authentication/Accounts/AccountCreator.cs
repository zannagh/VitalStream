// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Passkeys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Creates an account from a finished passkey registration: redeems the setup token or invite (if any), then saves the
/// account, its first passkey and its first session in one transaction. With phone setup on
/// (<see cref="PhoneSetupOptions.Enabled"/>) the account is made for phone keys, awaiting its phone, and the anchor
/// records its opt-in before the transaction commits; an account the anchor did not take is not made.
/// </summary>
public sealed class AccountCreator(
    BoundContextFactory contexts,
    SessionStore sessions,
    OneTimeTokenIntegrity tokenRows,
    ManifestAnchors anchors,
    IOptions<PhoneSetupOptions> phoneSetup,
    TimeProvider time)
{
    /// <summary>
    /// Whether a setup token or invite can be redeemed right now. Checked when a ceremony starts; the redemption itself
    /// happens atomically when it finishes. Looking a token up by hash is a read across users.
    /// </summary>
    public async Task<bool> IsRedeemableAsync(TokenPurpose purpose, byte[] hash, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(null);
        return await RedeemableAsync(context, purpose, hash, now, cancellationToken) is not null;
    }

    /// <summary>
    /// The new account's session, or null when the setup token or invite is no longer redeemable or the credential id is
    /// already taken.
    /// </summary>
    /// <remarks>
    /// The block is repeated on transient errors. If a commit went through but its reply was lost, the account already
    /// exists on the next attempt, and the session saved with it is returned.
    /// </remarks>
    public async Task<IssuedSession?> CreateAsync(
        RegistrationCeremony ceremony,
        Passkey passkey,
        CancellationToken cancellationToken)
    {
        var issued = sessions.Create(ceremony.UserId, SignInMethod.Passkey, passkey.Id);
        var now = time.GetUtcNow();
        await using var outer = contexts.For(ceremony.UserId);
        try
        {
            return await outer.Database.CreateExecutionStrategy().ExecuteAsync(
                token => CreateOnceAsync(ceremony, passkey, issued, now, token),
                cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
                                                  {
                                                      SqlState: PostgresErrorCodes.UniqueViolation,
                                                  })
        {
            // Another registration saved the same credential id first (the earlier check and the insert raced).
            return null;
        }
    }

    // The unused, unexpired row of this hash and purpose, only if it carries the server's tag (a code of one's own
    // turned into a setup token or moved to another inviter fails it).
    private async Task<OneTimeToken?> RedeemableAsync(
        VitalStreamDbContext context,
        TokenPurpose purpose,
        byte[] hash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var row = await context.OneTimeTokens.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(t => t.IdHash == hash && t.Purpose == purpose && t.UsedAt == null && t.ExpiresAt > now, cancellationToken);
        return row is not null && tokenRows.Verify(row) ? row : null;
    }

    // A bulk update on the token row, so that of two finishes racing for one token only one sees it unused. It bypasses
    // the save guard, which would refuse the setup token (no owner) and an invite (owned by the inviter).
    private async Task<bool> RedeemAsync(
        VitalStreamDbContext context,
        TokenPurpose purpose,
        byte[] hash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (await RedeemableAsync(context, purpose, hash, now, cancellationToken) is not { } row)
        {
            return false;
        }

        var redeemed = await context.OneTimeTokens.IgnoreQueryFilters()
            .Where(t => t.IdHash == hash && t.Purpose == purpose && t.RowMac == row.RowMac && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now), cancellationToken);
        return redeemed == 1;
    }

    private async Task<IssuedSession?> CreateOnceAsync(
        RegistrationCeremony ceremony,
        Passkey passkey,
        IssuedSession issued,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var context = contexts.For(ceremony.UserId);
        if (await context.Users.AnyAsync(cancellationToken))
        {
            return issued;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (ceremony.Grant is { } purpose && !await RedeemAsync(context, purpose, ceremony.GrantHash!, now, cancellationToken))
        {
            return null;
        }

        var phoneKeys = phoneSetup.Value.Enabled;
        context.Users.Add(new User
        {
            Id = ceremony.UserId,
            Name = ceremony.Name,
            IsOwner = ceremony.Grant == TokenPurpose.Setup,
            CreatedAt = now,
            KeyAuthority = phoneKeys ? KeyAuthority.Phone : KeyAuthority.Server,
            AccountState = phoneKeys ? AccountState.AwaitingPhone : AccountState.Ready,
            AccountStateSince = now,
            FirstReadyAt = phoneKeys ? null : now,
        });

        // Before the user row commits: a new account under phone keys never has a moment without its opt-in anchored, so
        // no server manifest is ever taken for it (a lost or unchecked anchor file takes nothing, and no account is made).
        if (phoneKeys && (anchors.IsLost || !anchors.StartCheck.IsCompleted || !anchors.RecordPhoneOptIn(ceremony.UserId, now)))
        {
            return null;
        }

        context.Passkeys.Add(passkey);
        context.Sessions.Add(issued.Session);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return issued;
    }
}
