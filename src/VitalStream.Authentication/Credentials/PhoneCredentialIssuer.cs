// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Notices;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Makes an API reader for an account whose phone holds the keys (docs/phone-keys.md): the id, secret and verifier as
/// <see cref="CredentialIssuer"/> makes them, but no wraps, since the server holds no key. It starts paused as
/// <see cref="CredentialPause.New"/> and reads nothing until the phone approves it with a credential grant, comparing the
/// receiver key's eight words. Only a reader with a receiver key may be made this way: a write client needs a signing
/// key, and a management key the phone's approval of its own kind.
/// </summary>
public sealed class PhoneCredentialIssuer(BoundContextFactory contexts, CredentialIntegrity integrity, CredentialGuard guard, TimeProvider time)
{
    public async Task<(CreateOutcome Outcome, IssuedCredential? Issued)> CreateAsync(
        Guid userId, string name, string[] scopes, byte[] publicKey, int lifetimeDays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        if (!CredentialScopes.IsReapprovable(scopes, publicKey) || CredentialScopes.HookGroups(scopes).Count > 0)
        {
            return (CreateOutcome.NotForPhone, null);
        }

        // Whole milliseconds, as the tag keeps it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = name, Scopes = scopes, CreatedAt = now, ExpiresAt = now.AddDays(lifetimeDays),
            PublicKey = publicKey, Verifier = [],
        };
        var secret = RandomNumberGenerator.GetBytes(ApiCredentialToken.SecretBytes);
        try
        {
            credential.Verifier = CredentialWraps.ComputeVerifier(secret, credential.Id);
            if (!await SaveAsync(credential, cancellationToken))
            {
                return (CreateOutcome.NotForPhone, null);
            }

            return (CreateOutcome.Created, new IssuedCredential(credential.Id, ApiCredentialToken.Format(credential.Id, secret), credential.ExpiresAt));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    // Under the account lock, and only while the account is still phone-keyed. Repeat-safe by the credential's id.
    private async Task<bool> SaveAsync(ApiCredential credential, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(credential.UserId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(credential.UserId);
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            if (await AccountLock.TakeAsync(context, credential.UserId, cancellationToken) is not { } epoch
                || !await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken) || !guard.IsAnchorReadable)
            {
                return false;
            }

            if (await context.ApiCredentials.AnyAsync(c => c.Id == credential.Id, cancellationToken))
            {
                return true;
            }

            var row = CredentialIssuer.Copy(credential);
            row.KeyEpoch = epoch;
            row.RowMac = integrity.Tag(row);
            (row.PausedAt, row.PauseReason) = (credential.CreatedAt, CredentialPause.New);
            context.ApiCredentials.Add(row);
            context.Notices.Add(NoticeRows.New(credential.UserId, NoticeKind.CredentialCreated, time.GetUtcNow(), credentialId: credential.Id));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
