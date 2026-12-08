// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Fido2NetLib;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// The owner's passkeys (docs/phone-keys.md, passkeys): listing, adding and removing them. The web adds and removes after a
/// fresh passkey sign-in (the endpoints check it). On an account whose keys are on its phone, only the pinned phone removes
/// passkeys, so a stolen passkey cannot remove the owner's. The last working passkey is never removed. A removal is
/// recorded in the anchor before the row goes, so the passkey signs nobody in even if its row comes back, and every
/// session it signed in is ended with its unlocked keys. Every change writes a notice, which the web and the phone show.
/// </summary>
public sealed partial class PasskeyManagement(
    BoundContextFactory contexts,
    PasskeyCeremonies passkeys,
    CeremonySealer ceremonies,
    PasskeyIntegrity integrity,
    ManifestAnchors anchors,
    KeyVault vault,
    TimeProvider time,
    ILogger<PasskeyManagement> logger)
{
    public async Task<IReadOnlyList<PasskeyListing>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return Listings(await WorkingAsync(context, userId, cancellationToken));
    }

    /// <summary>The list for the account's pinned phone; null for any other device, or when the server holds the keys.</summary>
    public async Task<IReadOnlyList<PasskeyListing>?> ListForPhoneAsync(Guid userId, Guid deviceId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return (await PinnedPhoneAsync(context, cancellationToken))?.PhoneId == deviceId
            ? Listings(await WorkingAsync(context, userId, cancellationToken))
            : null;
    }

    /// <summary>Whether the account's keys are on its phone: then the web may not remove passkeys.</summary>
    public async Task<bool> PhoneDecidesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        return await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken);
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

    /// <summary>Finishes adding a passkey from the owner's own ceremony; false when it does not verify or is taken already.</summary>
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
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // The same authenticator registered twice at once: the unique credential id took the first.
            return false;
        }
    }

    /// <summary>
    /// Removes one of the account's working passkeys, never the last one, under the account's lock: from the web
    /// (<paramref name="phone"/> null) only while the server holds the keys, else only from the pinned phone with its
    /// upload key's signature over the removal, signed within five minutes of now.
    /// </summary>
    public async Task<PasskeyRemoval> RemoveAsync(Guid userId, Guid passkeyId, PhoneRemoval? phone, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        var (outcome, ended) = await outer.Database.CreateExecutionStrategy()
            .ExecuteAsync(() => RemoveOnceAsync(userId, passkeyId, phone, cancellationToken));
        foreach (var session in ended)
        {
            vault.Lock(session);
        }

        return outcome;
    }

    public override string ToString() => nameof(PasskeyManagement);

    private static IReadOnlyList<PasskeyListing> Listings(List<Passkey> working) =>
        [.. working.OrderBy(p => p.CreatedAt)
            .Select(p => new PasskeyListing(p.Id, p.CreatedAt, Convert.ToHexStringLower(p.CredentialId.AsSpan(0, Math.Min(4, p.CredentialId.Length)))))];

    private static async Task<ManifestPhone?> PinnedPhoneAsync(VitalStreamDbContext context, CancellationToken cancellationToken) =>
        await context.Users.Where(PhoneKeyedAccount.Rule).Select(u => u.PhonePin).SingleOrDefaultAsync(cancellationToken) is { } pin
            ? PhoneManifestPinCodec.Decode(pin)?.Phone
            : null;

    [LoggerMessage(Level = LogLevel.Error, Message = "A passkey removal failed after the anchor recorded it; the notice was written on its own.")]
    private static partial void LogFailedAfterAnchor(ILogger logger, Exception exception);

    private async Task<(PasskeyRemoval Outcome, List<Guid> Ended)> RemoveOnceAsync(
        Guid userId, Guid passkeyId, PhoneRemoval? asked, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(userId);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await AccountLock.TakeAsync(context, userId, cancellationToken);
        var phone = await PinnedPhoneAsync(context, cancellationToken);
        var now = time.GetUtcNow();
        var refusal = (phone, asked) switch
        {
            (not null, null) => PasskeyRemoval.PhoneDecides,
            (null, not null) => PasskeyRemoval.NotFound,
            ({ } pinned, { } request) when request.DeviceId != pinned.PhoneId
                || !PasskeyRemovalSignature.IsValid(pinned.UploadPublicKey, userId, passkeyId, request.AtMs, request.Signature, now)
                => PasskeyRemoval.PhoneDecides,
            _ => (PasskeyRemoval?)null,
        };
        var phoneDeviceId = asked?.DeviceId;
        var working = await WorkingAsync(context, userId, cancellationToken);
        refusal ??= !working.Any(p => p.Id == passkeyId) ? PasskeyRemoval.NotFound
            : working.Count == 1 ? PasskeyRemoval.LastOne
            : null;
        if (refusal is { } refused)
        {
            return (refused, []);
        }

        var rows = await context.Passkeys.Select(p => p.Id).ToListAsync(cancellationToken);
        anchors.RemovePasskey(userId, passkeyId, now, rows);
        try
        {
            var ended = await context.Sessions.Where(s => s.PasskeyId == passkeyId).Select(s => s.Id).ToListAsync(cancellationToken);
            await context.Sessions.Where(s => s.PasskeyId == passkeyId).ExecuteDeleteAsync(cancellationToken);
            await context.Passkeys.Where(p => p.Id == passkeyId).ExecuteDeleteAsync(cancellationToken);
            context.Notices.Add(NoticeRows.New(userId, NoticeKind.PasskeyRemoved, now, deviceId: phoneDeviceId));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (PasskeyRemoval.Removed, ended);
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException or TimeoutException)
        {
            // The anchor already refuses the passkey: the owner still hears of it.
            LogFailedAfterAnchor(logger, exception);
            await NoticeAloneAsync(userId, now, phoneDeviceId);
            throw;
        }
    }

    private async Task NoticeAloneAsync(Guid userId, DateTimeOffset now, Guid? deviceId)
    {
        await using var context = contexts.For(userId);
        context.Notices.Add(NoticeRows.New(userId, NoticeKind.PasskeyRemoved, now, deviceId: deviceId));
        await context.SaveChangesAsync(CancellationToken.None);
    }

    // The passkeys that can sign in: tagged by this server and not removed.
    private async Task<List<Passkey>> WorkingAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken) =>
        [.. (await context.Passkeys.AsNoTracking().ToListAsync(cancellationToken))
            .Where(p => integrity.Verify(p) && !anchors.IsPasskeyRemoved(userId, p.Id))];
}
