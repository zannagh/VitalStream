// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// The owner's freeze (docs/phone-keys.md, failures and attacks): after a fresh passkey sign-in, no manifest that changes
/// the phone, its identity key or the recovery is taken for 72 hours; a recovery that proves the code still goes through.
/// Recorded in the anchor before the notice commits, so a database writer can neither lift nor hide it.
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

        var until = now + RecoveryDevicePolicy.Freeze;
        anchors.FreezePhoneKeys(userId, until);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PhoneKeysFrozen, now));
        await context.SaveChangesAsync(cancellationToken);
        return anchors.PhoneFrozenUntil(userId, now);
    }
}
