// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class ChangeSeqBackfillTests
{
    [PostgresFact]
    public async Task ExistingSamples_AreNumberedInUploadOrder()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var start = accounts.Alice.Sample.UploadedAt;
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        // Saved one by one in an order that is not the upload order.
        foreach (var day in new[] { 4, 1, 3, -2, 2 })
        {
            var sample = accounts.Alice.NewSample(Guid.NewGuid());
            sample.UploadedAt = start.AddDays(day);
            context.Samples.Add(sample);
            await context.SaveChangesAsync();
        }

        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialCreate");
        await migrator.MigrateAsync();

        var all = await context.Samples.IgnoreQueryFilters().AsNoTracking().OrderBy(s => s.ChangeSeq).ToListAsync();
        Assert.Equal(7, all.Count);
        Assert.True(all[0].ChangeSeq > 0);
        Assert.Equal(all.Count, all.Select(s => s.ChangeSeq).Distinct().Count());
        Assert.Equal(all.Select(s => s.UploadedAt).Order(), all.Select(s => s.UploadedAt));

        var next = accounts.Alice.NewSample(Guid.NewGuid());
        await using var fresh = accounts.Database.CreateContext(accounts.Alice.User.Id);
        fresh.Samples.Add(next);
        await fresh.SaveChangesAsync();
        Assert.True(next.ChangeSeq > all[^1].ChangeSeq);
    }
}
