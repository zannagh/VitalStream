// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Formats.Cbor;
using System.Security.Cryptography;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// WebAuthn registration and sign-in. Challenges come from the server and are checked by the library together with the
/// origin, the RP id hash, user verification (required) and the signature counter. Every failure looks the same to the
/// caller: null. Passkey rows carry an integrity tag (<see cref="PasskeyIntegrity"/>) that is checked before a sign-in.
/// </summary>
public sealed class PasskeyCeremonies(IFido2 fido2, BoundContextFactory contexts, PasskeyIntegrity integrity, ManifestAnchors anchors, TimeProvider time)
{
    private static readonly AuthenticatorSelection Selection = new()
    {
        ResidentKey = ResidentKeyRequirement.Required,
        UserVerification = UserVerificationRequirement.Required,
    };

    /// <summary>
    /// Options for creating a discoverable passkey for a new account, or another one for an existing account, which
    /// <paramref name="exclude"/> (its passkeys' credential ids) keeps from registering the same authenticator twice.
    /// </summary>
    public CredentialCreateOptions CreationOptions(Guid userId, string name, IReadOnlyList<byte[]>? exclude = null)
    {
        return fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = userId.ToByteArray(), Name = name, DisplayName = name },
            ExcludeCredentials = [.. (exclude ?? []).Select(id => new PublicKeyCredentialDescriptor(id))],
            AuthenticatorSelection = Selection,
            AttestationPreference = AttestationConveyancePreference.None,
        });
    }

    /// <summary>The verified passkey, not yet saved, or null.</summary>
    public async Task<Passkey?> VerifyRegistrationAsync(
        RegistrationCeremony ceremony,
        AuthenticatorAttestationRawResponse response,
        CancellationToken cancellationToken)
    {
        if (response.Response is null)
        {
            return null;
        }

        // The library's uniqueness callback is not used: a database error inside it would be taken for a bad passkey.
        RegisteredPublicKeyCredential credential;
        try
        {
            credential = await fido2.MakeNewCredentialAsync(
                new MakeNewCredentialParams
                {
                    AttestationResponse = response,
                    OriginalOptions = ceremony.Options,
                    IsCredentialIdUniqueToUserCallback = (_, _) => Task.FromResult(true),
                },
                cancellationToken);
        }
        catch (Exception exception) when (IsVerificationFailure(exception))
        {
            return null;
        }

        if (!await IsUnusedAsync(credential.Id, cancellationToken))
        {
            return null;
        }

        var passkey = new Passkey
        {
            Id = Guid.NewGuid(),
            UserId = ceremony.UserId,
            CredentialId = credential.Id,
            PublicKey = credential.PublicKey,
            SignCount = credential.SignCount,
            CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds()),
        };
        passkey.RowMac = integrity.Tag(passkey);
        return passkey;
    }

    /// <summary>Options for signing in with any discoverable passkey of this relying party.</summary>
    public AssertionOptions LoginOptions()
    {
        return fido2.GetAssertionOptions(new GetAssertionOptionsParams
        {
            UserVerification = UserVerificationRequirement.Required,
        });
    }

    /// <summary>The account and the passkey that signed in, or null. A successful sign-in advances the stored counter.</summary>
    public async Task<PasskeySignIn?> VerifyLoginAsync(
        LoginCeremony ceremony,
        AuthenticatorAssertionRawResponse response,
        CancellationToken cancellationToken)
    {
        // Discoverable credentials always return the user handle; without it the library would skip the owner check.
        if (response.RawId is not { Length: > 0 } || response.Response?.UserHandle is not { Length: > 0 })
        {
            return null;
        }

        // A row added or changed in the database without the instance key fails its tag and signs nobody in, and a removed
        // passkey stays removed even if its row comes back (a restore, a database writer): the anchor keeps it.
        var passkey = await FindAsync(response.RawId, cancellationToken);
        if (passkey is null || !integrity.Verify(passkey) || anchors.IsDeleted(passkey.UserId) || anchors.IsPasskeyRemoved(passkey.UserId, passkey.Id))
        {
            return null;
        }

        var verified = await VerifyAssertionAsync(ceremony, response, passkey, cancellationToken);
        if (verified is null)
        {
            return null;
        }

        // Compare-and-set: of two sign-ins racing with one counter value, only one wins.
        await using var context = contexts.For(passkey.UserId);
        var updated = await context.Passkeys
            .Where(p => p.Id == passkey.Id && p.SignCount == passkey.SignCount)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.SignCount, (long)verified.SignCount), cancellationToken);
        return updated == 1 ? new PasskeySignIn(passkey.UserId, passkey.Id) : null;
    }

    // What malformed or hostile input makes the library throw, including key maps with missing or mistyped entries. No
    // database access happens inside the library calls, so an InvalidOperationException here cannot be a database failure.
    private static bool IsVerificationFailure(Exception exception)
    {
        return exception is Fido2VerificationException or CborContentException or FormatException or ArgumentException or
            CryptographicException or NotSupportedException or InvalidOperationException or KeyNotFoundException or
            InvalidCastException;
    }

    private async Task<VerifyAssertionResult?> VerifyAssertionAsync(
        LoginCeremony ceremony,
        AuthenticatorAssertionRawResponse response,
        Passkey passkey,
        CancellationToken cancellationToken)
    {
        var owner = passkey.UserId.ToByteArray();
        try
        {
            return await fido2.MakeAssertionAsync(
                new MakeAssertionParams
                {
                    AssertionResponse = response,
                    OriginalOptions = ceremony.Options,
                    StoredPublicKey = passkey.PublicKey,
                    StoredSignatureCounter = (uint)passkey.SignCount,
                    IsUserHandleOwnerOfCredentialIdCallback = (args, _) =>
                        Task.FromResult(args.UserHandle.AsSpan().SequenceEqual(owner)),
                },
                cancellationToken);
        }
        catch (Exception exception) when (IsVerificationFailure(exception))
        {
            return null;
        }
    }

    // Looking a credential up by its id is a read across users: nobody is signed in yet.
    private async Task<Passkey?> FindAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(null);
        return await context.Passkeys.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(p => p.CredentialId == credentialId, cancellationToken);
    }

    private async Task<bool> IsUnusedAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        await using var context = contexts.For(null);
        return !await context.Passkeys.IgnoreQueryFilters().AnyAsync(p => p.CredentialId == credentialId, cancellationToken);
    }
}
