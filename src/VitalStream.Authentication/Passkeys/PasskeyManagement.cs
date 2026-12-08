// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// The owner's passkeys (docs/phone-keys.md, passkeys): listing them, adding one and removing one, each after a fresh sign-in (the
/// endpoints check it). The last working passkey cannot be removed. A removal is recorded in the anchor before the row
/// goes, so the passkey signs nobody in even if its row comes back. Every change writes a notice, which the web and the
/// phone show.
/// </summary>
public sealed class PasskeyManagement(
    BoundContextFactory contexts,
    PasskeyCeremonies passkeys,
    CeremonySealer ceremonies,
    PasskeyIntegrity integrity,
    ManifestAnchors anchors,
    TimeProvider time)
{
    public async Task<IReadOnlyList<PasskeyListing>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return [.. (await WorkingAsync(context, userId, cancellationToken))
            .OrderBy(p => p.CreatedAt)
            .Select(p => new PasskeyListing(p.Id, p.CreatedAt, Convert.ToHexStringLower(p.CredentialId.AsSpan(0, Math.Min(4, p.CredentialId.Length)))))];
    }

    /// <summary>Starts adding a passkey: the sealed ceremony and the options for the browser, which exclude the account's own.</summary>
    public async Task<(SealedCeremony Ceremony, CredentialCreateOptions Options)> StartAddAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        var name = await context.Users.Select(u => u.Name).SingleAsync(cancellationToken);
        var exclude = await context.Passkeys.Select(p => p.CredentialId).ToListAsync(cancellationToken);
        var options = passkeys.CreationOptions(userId, name, exclude);
        return (ceremonies.SealAddition(new RegistrationCeremony(options, userId, name, null, null)), options);
    }

    /// <summary>Finishes adding a passkey from the owner's own ceremony; false when it does not verify.</summary>
    public async Task<bool> FinishAddAsync(
        Guid userId, RegistrationCeremony? ceremony, AuthenticatorAttestationRawResponse? response, CancellationToken cancellationToken)
    {
        if (ceremony is null || ceremony.UserId != userId || response is null
            || await passkeys.VerifyRegistrationAsync(ceremony, response, cancellationToken) is not { } passkey)
        {
            return false;
        }

        await using var context = contexts.For(userId);
        context.Passkeys.Add(passkey);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PasskeyAdded, time.GetUtcNow()));
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Removes one of the account's working passkeys, never the last one; under the account's lock.</summary>
    public async Task<PasskeyRemoval> RemoveAsync(Guid userId, Guid passkeyId, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(() => RemoveOnceAsync(userId, passkeyId, cancellationToken));
    }

    public override string ToString() => nameof(PasskeyManagement);

    private async Task<PasskeyRemoval> RemoveOnceAsync(Guid userId, Guid passkeyId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var working = await WorkingAsync(context, userId, cancellationToken);
        if (!working.Any(p => p.Id == passkeyId))
        {
            return PasskeyRemoval.NotFound;
        }

        if (working.Count == 1)
        {
            return PasskeyRemoval.LastOne;
        }

        anchors.RemovePasskey(userId, passkeyId);
        await context.Passkeys.Where(p => p.Id == passkeyId).ExecuteDeleteAsync(cancellationToken);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PasskeyRemoved, time.GetUtcNow()));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return PasskeyRemoval.Removed;
    }

    // The passkeys that can sign in: tagged by this server and not removed.
    private async Task<List<Passkey>> WorkingAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken) =>
        [.. (await context.Passkeys.AsNoTracking().ToListAsync(cancellationToken))
            .Where(p => integrity.Verify(p) && !anchors.IsPasskeyRemoved(userId, p.Id))];
}
