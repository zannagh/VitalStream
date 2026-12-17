// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Notices;
using VitalStream.Authentication.Webhooks;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Makes an API reader for an account whose phone holds the keys (docs/phone-keys.md): a random id, a 256-bit secret
/// that only authenticates, and its verifier, but no wraps, since the server holds no key. It starts paused as
/// <see cref="CredentialPause.New"/> and reads nothing until the phone approves it with a credential grant, comparing the
/// receiver key's eight words. A reader with a receiver key, or a write client of whole groups with its Ed25519 signing key
/// (kept in <see cref="ApiCredential.PublicKey"/>; the phone approves it with a write grant), may be made this way.
/// A management key (<see cref="CreateManagementAsync"/>) holds no group keys here and needs no approval: each webhook it
/// makes waits for the phone's (docs/phone-keys.md, PR 12b).
/// </summary>
public sealed class PhoneCredentialIssuer(
    BoundContextFactory contexts, CredentialIntegrity integrity, CredentialGuard guard, WriteGrants grants, TimeProvider time)
{
    public async Task<(CreateOutcome Outcome, IssuedCredential? Issued)> CreateAsync(
        Guid userId, string name, string[] scopes, byte[] publicKey, int lifetimeDays, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        var reader = CredentialScopes.IsReapprovable(scopes, publicKey) && CredentialScopes.HookGroups(scopes).Count == 0;
        if (!reader && !CredentialScopes.IsPhoneWriter(scopes, publicKey))
        {
            return (CreateOutcome.NotForPhone, null);
        }

        return await IssueAsync(userId, name, scopes, publicKey, TimeSpan.FromDays(lifetimeDays), cancellationToken);
    }

    /// <summary>
    /// Makes a management key with no group keys: it is in force at once, and every webhook it makes is made paused and
    /// without keys (<see cref="PhoneApprovalKeySource"/>) until the phone approves it.
    /// </summary>
    public Task<(CreateOutcome Outcome, IssuedCredential? Issued)> CreateManagementAsync(
        Guid userId, string name, string[] scopes, byte[] publicKey, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        return CredentialScopes.IsManagement(scopes)
            ? IssueAsync(userId, name, scopes, publicKey, lifetime, cancellationToken)
            : Task.FromResult<(CreateOutcome, IssuedCredential?)>((CreateOutcome.NotForPhone, null));
    }

    // A fresh entity per attempt, so a retried attempt never sees rows a failed one was tracking.
    internal static ApiCredential Copy(ApiCredential c) => new()
    {
        Id = c.Id, UserId = c.UserId, Name = c.Name, Verifier = c.Verifier, Scopes = c.Scopes, KeyEpoch = c.KeyEpoch,
        CreatedAt = c.CreatedAt, ExpiresAt = c.ExpiresAt, RowMac = c.RowMac, PublicKey = c.PublicKey, IssuedBy = c.IssuedBy, PublicKeyFrom = c.PublicKeyFrom,
        WebhookId = c.WebhookId, PausedAt = c.PausedAt, PauseReason = c.PauseReason,
    };

    private async Task<(CreateOutcome Outcome, IssuedCredential? Issued)> IssueAsync(
        Guid userId, string name, string[] scopes, byte[] publicKey, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        // Whole milliseconds, as the tag keeps it.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        var credential = new ApiCredential
        {
            Id = Guid.NewGuid(), UserId = userId, Name = name, Scopes = scopes, CreatedAt = now, ExpiresAt = now + lifetime,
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

            var token = CredentialScopes.IsManagement(scopes) ? ManagementToken.Format(credential.Id, secret) : ApiCredentialToken.Format(credential.Id, secret);
            return (CreateOutcome.Created, new IssuedCredential(credential.Id, token, credential.ExpiresAt));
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

            // Recorded outside Postgres before the commit, as for any credential that may write.
            if (CredentialScopes.WritableTypes(credential.Scopes).Count > 0)
            {
                grants.Grant(credential.Id, credential.UserId);
            }

            // A management key reads nothing and is in force at once; anything else waits for the phone.
            var management = CredentialScopes.IsManagement(credential.Scopes);
            var row = Copy(credential);
            row.KeyEpoch = epoch;
            row.RowMac = integrity.Tag(row);
            if (!management)
            {
                (row.PausedAt, row.PauseReason) = (credential.CreatedAt, CredentialPause.New);
            }

            context.ApiCredentials.Add(row);
            var kind = management ? NoticeKind.ManagementKeyCreated : NoticeKind.CredentialCreated;
            context.Notices.Add(NoticeRows.New(credential.UserId, kind, time.GetUtcNow(), credentialId: credential.Id));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }
}
