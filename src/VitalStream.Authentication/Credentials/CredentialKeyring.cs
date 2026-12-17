// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.CredentialGrants;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Which groups an API key reads: its read scopes (covered by the row's tag, checked when it authenticated) that its grant
/// from the account's phone covers while that grant is in force (<see cref="CredentialGrantAccess"/>). A paused key, a
/// key without a grant, and any key of an account whose phone does not hold the keys read nothing.
/// </summary>
public sealed class CredentialKeyring(BoundContextFactory contexts, CredentialGrantAccess grants)
{
    /// <summary>The readable groups, sorted by name.</summary>
    public async Task<IReadOnlyList<string>> ReadableGroupsAsync(ApiCredential credential, CancellationToken cancellationToken) =>
        (await ReadingAsync(credential, cancellationToken)).Groups;

    /// <summary>The reader its grant's wraps are served to, and the readable groups, sorted by name.</summary>
    public async Task<(SealedReader Reader, IReadOnlyList<string> Groups)> ReadingAsync(ApiCredential credential, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.PublicKey is null)
        {
            return (SealedReader.Of(credential), []);
        }

        await using var context = contexts.For(credential.UserId);
        var granted = CredentialScopes.ReadGroups(credential.Scopes);
        if (!await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return (SealedReader.Of(credential), []);
        }

        return await grants.InForceAsync(context, credential, cancellationToken) is { } held
            ? (held.Reader, [.. held.Groups.Where(granted.Contains).Select(TypeGroupNames.NameOf).Order(StringComparer.Ordinal)])
            : (SealedReader.Of(credential), []);
    }
}
