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

    /// <summary>
    /// <see cref="TakeAsync"/>, waiting at most <paramref name="wait"/> for the lock (Postgres error 55P03 after that,
    /// see <see cref="PostgresErrors.LockNotAvailable"/>). For requests a client sends again, so they do not queue up.
    /// The limit applies to the account lock only: once it is held, the transaction's later statements wait as usual.
    /// </summary>
    public static async Task<int?> TakeWithinAsync(VitalStreamDbContext context, Guid userId, TimeSpan wait, CancellationToken cancellationToken)
    {
        var milliseconds = (long)wait.TotalMilliseconds;
        await context.Database.ExecuteSqlAsync($"SELECT set_config('lock_timeout', {milliseconds + "ms"}, true)", cancellationToken);
        var epoch = await TakeAsync(context, userId, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout TO DEFAULT", cancellationToken);
        return epoch;
    }
}
