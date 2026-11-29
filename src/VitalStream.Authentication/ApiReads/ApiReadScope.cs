// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// Runs one API read in a read-only, repeatable-read transaction bound to the credential's account, so all its
/// queries see one snapshot, and with <see cref="ApiReadLimits.StatementTimeout"/> as a backstop against a query that
/// walks too much. Transient errors repeat the whole read with a new context.
/// </summary>
internal static class ApiReadScope
{
    private const string Begin = "SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '" + ApiReadLimits.StatementTimeout + "'";

    public static async Task<T> RunAsync<T>(BoundContextFactory contexts, Guid userId, Func<VitalStreamDbContext, CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        await using var outer = contexts.For(userId);
        return await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var context = contexts.For(userId);
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(Begin, cancellationToken);
            var result = await read(context, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }
}
