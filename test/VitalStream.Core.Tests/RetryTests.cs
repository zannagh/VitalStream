// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class RetryTests
{
    [PostgresFact]
    public async Task ADeadlockedBlock_IsRunAgain()
    {
        using var database = PostgresTestDatabase.Create();
        await using var context = database.CreateContext(null);
        var attempts = 0;

        await context.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            if (++attempts == 1)
            {
                // The server's own error code for a deadlock victim.
                await context.Database.ExecuteSqlRawAsync(
                    "DO $$ BEGIN RAISE EXCEPTION USING ERRCODE = 'deadlock_detected'; END $$");
            }
        });

        Assert.Equal(2, attempts);
    }
}
