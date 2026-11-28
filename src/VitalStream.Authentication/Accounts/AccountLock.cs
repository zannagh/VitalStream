// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.Accounts;

/// <summary>
/// Locks the account's row until the transaction ends and returns its key epoch (null: no such account). Enrollment,
/// uploads, deletes and the notices that must not repeat take it first, so their checks cannot race; key changes and
/// resets update the same row, so they wait for those and vice versa.
/// </summary>
internal static class AccountLock
{
    public static async Task<int?> TakeAsync(VitalStreamDbContext context, Guid userId, CancellationToken cancellationToken)
    {
        var epochs = await context.Database
            .SqlQuery<int>($"""SELECT key_epoch AS "Value" FROM users WHERE id = {userId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return epochs.Count == 1 ? epochs[0] : null;
    }
}
