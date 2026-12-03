// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Which groups an API key reads: its read scopes (covered by the row's tag, checked when it authenticated) for which it
/// holds a wrap of the newest epoch. The server cannot open those wraps; a forged one only fails at the client.
/// </summary>
public sealed class CredentialKeyring(BoundContextFactory contexts)
{
    /// <summary>The readable groups, sorted by name.</summary>
    public async Task<IReadOnlyList<string>> ReadableGroupsAsync(ApiCredential credential, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (credential.PublicKey is null)
        {
            return [];
        }

        await using var context = contexts.For(credential.UserId);
        var granted = CredentialScopes.ReadGroups(credential.Scopes);
        var newest = await context.GroupKeys.AsNoTracking()
            .Where(g => granted.Contains(g.Group))
            .GroupBy(g => g.Group)
            .Select(g => new { Group = g.Key, Epoch = g.Max(k => k.GroupEpoch) })
            .ToListAsync(cancellationToken);
        var held = (await context.KeyWraps.AsNoTracking()
            .Where(w => w.Kind == KeyWrapKind.Credential && w.CredentialId == credential.Id && w.Group != null)
            .Select(w => new { Group = w.Group!.Value, Epoch = w.GroupEpoch!.Value })
            .ToListAsync(cancellationToken)).ToHashSet();
        return [.. newest.Where(held.Contains).Select(g => TypeGroupNames.NameOf(g.Group)).Order(StringComparer.Ordinal)];
    }
}
