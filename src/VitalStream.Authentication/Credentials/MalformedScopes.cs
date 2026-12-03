// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Scopes nobody can even read (an array of arrays) would fail every query that loads the row. Only a database writer makes
/// them, and they pass no tag, so they are emptied before the rows are loaded; the row stays and shows as tampered.
/// </summary>
public static class MalformedScopes
{
    public static Task EmptyAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Database.ExecuteSqlAsync(
            $"UPDATE api_credentials SET scopes = '{{}}', row_mac = NULL WHERE user_id = {userId} AND array_ndims(scopes) > 1", cancellationToken);
    }
}
