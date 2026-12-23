// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.PhoneKeys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The owner's freeze (docs/phone-keys.md, failures and attacks): after a fresh passkey sign-in, no manifest that changes
/// the phone or its identity key is taken for 72 hours, from any device. A recovery is not stopped by it; what stops one
/// is the pinned phone's cancel (with seven days without recoveries after it), its new recovery code, or the owner's
/// cancel on the web (<see cref="PhoneRecoveryControls"/>). Recorded in the anchor before the notice commits, so a
/// database writer can neither lift nor hide it.
/// </summary>
public sealed class PhoneKeysFreeze(BoundContextFactory contexts, ManifestAnchors anchors, TimeProvider time)
{
    /// <summary>Until when the keys are frozen now; null when the account is not phone-keyed.</summary>
    public async Task<DateTimeOffset?> FreezeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var context = contexts.For(userId);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return null;
        }

        // First, without waiting for anything: from now on no change of the phone passes the intake.
        anchors.FreezePhoneKeys(userId, now + RecoveryDevicePolicy.Freeze);

        // A caller that goes away now must not leave the keys frozen without the notice.
        await context.Database.CreateExecutionStrategy().ExecuteAsync(() => EndProposalsAsync(userId, now));
        return anchors.PhoneFrozenUntil(userId, now);
    }

    // Then under the account's lock, which a change on its way holds: what an earlier one left proposed ends.
    private async Task EndProposalsAsync(Guid userId, DateTimeOffset now)
    {
        var cancellationToken = CancellationToken.None;
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        await PhoneProposals.EndAsync(context, anchors, userId, cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneKeysFrozen, now));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
