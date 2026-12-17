// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;

namespace VitalStream.Web.Credentials;

/// <summary>
/// What a replacement of a stopped credential may read: the read scopes of its row, which must pass its integrity tag, so
/// a scope added in the database earns nothing; the replacement waits for the phone's approval like any new reader. Only
/// a credential that reads and nothing else, and that a key change of the server stopped (its key epoch is not the
/// account's), can be replaced from the web: one still current holds no server wraps to take groups from.
/// </summary>
public static class CredentialReplacement
{
    /// <summary>The group names to give the replacement; null when the credential cannot be replaced (not found, revoked, tampered, current, or it writes).</summary>
    public static async Task<IReadOnlyList<string>?> GroupsAsync(
        Guid credentialId,
        IDbContextFactory<VitalStreamDbContext> contexts,
        CredentialGuard guard,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await DamagedRows.MarkAsync(context, context.CurrentUserId!.Value, cancellationToken);
        var row = await context.ApiCredentials.AsNoTracking().SingleOrDefaultAsync(c => c.Id == credentialId, cancellationToken);
        if (row is null || !guard.IsSound(row) || !IsReadOnly(row.Scopes))
        {
            return null;
        }

        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        if (row.KeyEpoch == epoch)
        {
            return null;
        }

        var groups = CredentialScopes.ReadGroups(row.Scopes);
        return groups.Count == 0 ? null : [.. groups.Order().Select(TypeGroupNames.NameOf)];
    }

    public static bool IsReadOnly(IReadOnlyList<string> scopes) =>
        scopes.Count > 0 && scopes.All(s => s?.StartsWith(CredentialScopes.ReadPrefix, StringComparison.Ordinal) == true);
}
