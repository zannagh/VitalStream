// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class TriggerFunctionTests
{
    [PostgresFact]
    public async Task EveryTriggerFunction_PinsItsSearchPath()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(null);

        var settings = await context.Database.SqlQuery<string>(
            $"""
            SELECT proname || ': ' || array_to_string(proconfig, ';') AS "Value" FROM pg_proc
            WHERE proname LIKE 'vitalstream\_%' ORDER BY proname
            """).ToListAsync();

        Assert.Equal(
            [
                "vitalstream_count_stored: search_path=pg_catalog, public, pg_temp",
                "vitalstream_reject_owner_change: search_path=pg_catalog, public, pg_temp",
                "vitalstream_reject_revoked_credential_wrap: search_path=pg_catalog, public, pg_temp",
                "vitalstream_stamp_sample_change: search_path=pg_catalog, public, pg_temp",
            ],
            settings);
    }

    [PostgresFact]
    public async Task ATemporarySequenceOfTheSameName_IsNotUsed()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        await context.Database.OpenConnectionAsync();
        await context.Database.ExecuteSqlAsync($"CREATE TEMPORARY SEQUENCE samples_change_seq START 900000000");
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        context.Samples.Add(sample);

        await context.SaveChangesAsync();

        Assert.True(sample.ChangeSeq < 900_000_000);
    }
}
