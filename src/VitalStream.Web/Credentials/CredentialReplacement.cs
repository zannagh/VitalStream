// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;

namespace VitalStream.Web.Credentials;

/// <summary>
/// What a replacement of a credential may read. Never taken from the credential's scopes text alone: the row must pass
/// its integrity tag, and while its keys are current the groups must also be ones its key wraps cover, so a scope added
/// in the database earns nothing. Only a credential that reads and nothing else can be replaced from the web.
/// </summary>
public static class CredentialReplacement
{
    /// <summary>The group names to give the replacement; null when the credential cannot be replaced (not found, revoked, tampered, or it writes).</summary>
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

        var groups = CredentialScopes.ReadGroups(row.Scopes).ToList();
        var epoch = await context.Users.Select(u => u.KeyEpoch).SingleAsync(cancellationToken);
        if (row.KeyEpoch == epoch)
        {
            var wrapped = await context.KeyWraps.AsNoTracking()
                .Where(w => w.CredentialId == credentialId && w.Group != null)
                .Select(w => w.Group!.Value)
                .Distinct()
                .ToListAsync(cancellationToken);
            groups = [.. groups.Intersect(wrapped)];
        }

        return groups.Count == 0 ? null : [.. groups.Order().Select(TypeGroupNames.NameOf)];
    }

    public static bool IsReadOnly(IReadOnlyList<string> scopes) =>
        scopes.Count > 0 && scopes.All(s => s?.StartsWith(CredentialScopes.ReadPrefix, StringComparison.Ordinal) == true);
}
