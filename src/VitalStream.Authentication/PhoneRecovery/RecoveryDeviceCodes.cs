// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneRecovery;

/// <summary>
/// Codes of the recovery QR (docs/phone-keys.md, recovery), made like setup codes (<see cref="SingleUseCodes"/>): the web
/// page "Recover on a new iPhone" shows one, only to a session with a passkey sign-in at most 10 minutes old (the endpoint
/// checks that), and only for a ready account whose phone holds its keys. A new iPhone enrols with it as the account's
/// recovery device (<see cref="RecoveryDevices"/>).
/// </summary>
public sealed class RecoveryDeviceCodes(BoundContextFactory contexts, SingleUseCodes codes, TimeProvider time)
{
    /// <summary>A new code, or null when the account is not a ready one whose phone holds its keys.</summary>
    public async Task<IssuedSetupCode?> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => AttemptAsync(userId, cancellationToken));
    }

    public override string ToString() => nameof(RecoveryDeviceCodes);

    private async Task<IssuedSetupCode?> AttemptAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (await AccountLock.TakeAsync(context, userId, cancellationToken) is null
            || !await context.Users.Where(PhoneKeyedAccount.Rule).AnyAsync(u => u.AccountState == AccountState.Ready, cancellationToken))
        {
            return null;
        }

        var issued = await codes.ReplaceAsync(context, TokenPurpose.RecoveryDevice, userId, time.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return issued;
    }
}
