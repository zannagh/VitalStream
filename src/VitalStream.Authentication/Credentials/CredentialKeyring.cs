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
/// Which groups an API key reads: its read scopes (covered by the row's tag, checked when it authenticated) for which it
/// holds a wrap of the newest epoch. The server cannot open those wraps; a forged one only fails at the client. After the
/// move to phone keys, the read scopes its grant from the phone covers while that grant is in force
/// (<see cref="CredentialGrantAccess"/>); a paused key reads nothing.
/// </summary>
public sealed class CredentialKeyring(BoundContextFactory contexts, CredentialGrantAccess grants)
{
    /// <summary>The readable groups, sorted by name.</summary>
    public async Task<IReadOnlyList<string>> ReadableGroupsAsync(ApiCredential credential, CancellationToken cancellationToken) =>
        (await ReadingAsync(credential, cancellationToken)).Groups;

    /// <summary>The reader its wraps are served to, and the readable groups, sorted by name.</summary>
    public async Task<(SealedReader Reader, IReadOnlyList<string> Groups)> ReadingAsync(ApiCredential credential, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.PublicKey is null)
        {
            return (SealedReader.Of(credential), []);
        }

        await using var context = contexts.For(credential.UserId);
        var granted = CredentialScopes.ReadGroups(credential.Scopes);
        if (await context.Users.AnyAsync(PhoneKeyedAccount.Rule, cancellationToken))
        {
            return await grants.InForceAsync(context, credential, cancellationToken) is { } held
                ? (held.Reader, [.. held.Groups.Where(granted.Contains).Select(TypeGroupNames.NameOf).Order(StringComparer.Ordinal)])
                : (SealedReader.Of(credential), []);
        }

        var newest = await context.GroupKeys.AsNoTracking()
            .Where(g => granted.Contains(g.Group))
            .GroupBy(g => g.Group)
            .Select(g => new { Group = g.Key, Epoch = g.Max(k => k.GroupEpoch) })
            .ToListAsync(cancellationToken);
        var wrapped = (await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credential.Id && w.Group != null)
            .Select(w => new { Group = w.Group!.Value, Epoch = w.GroupEpoch!.Value })
            .ToListAsync(cancellationToken)).ToHashSet();
        return (SealedReader.Of(credential), [.. newest.Where(wrapped.Contains).Select(g => TypeGroupNames.NameOf(g.Group)).Order(StringComparer.Ordinal)]);
    }
}
