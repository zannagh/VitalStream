// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class UserIsolationReadTests
{
    [PostgresFact]
    public async Task EveryTable_ReturnsOnlyTheCurrentUsersRows()
    {
        using var accounts = await TwoAccounts.CreateAsync();

        foreach (var account in new[] { accounts.Alice, accounts.Bob })
        {
            await using var context = accounts.Database.CreateContext(account.User.Id);
            foreach (var entityType in context.Model.GetEntityTypes())
            {
                var all = await EntitySets.OwnersAsync(context, entityType, unfiltered: true);
                var visible = await EntitySets.OwnersAsync(context, entityType);

                // Two rows exist, one per account; if not, the seed misses this table and the test would prove nothing.
                Assert.True(all.Count == 2, $"{entityType.ClrType.Name}: seed one row per account.");
                Assert.Equal([account.User.Id], visible);
            }
        }
    }

    [PostgresFact]
    public async Task EveryTable_IsEmptyWhenNobodyIsSignedIn()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(null);

        foreach (var entityType in context.Model.GetEntityTypes())
        {
            Assert.Empty(await EntitySets.OwnersAsync(context, entityType));
        }
    }

    [PostgresFact]
    public async Task LookupByAnotherUsersKey_FindsNothing()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var bob = accounts.Bob;
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        Assert.Null(await context.Users.FindAsync(bob.User.Id));
        Assert.Null(await context.Devices.FindAsync(bob.Device.Id));
        Assert.Null(await context.ApiCredentials.FindAsync(bob.Credential.Id));
        Assert.Null(await context.DataKeys.FindAsync(bob.DataKey.Id));
        Assert.Null(await context.Samples.FindAsync(bob.User.Id, bob.Sample.Uuid));
        Assert.False(await context.Samples.AnyAsync(s => s.UserId == bob.User.Id));
    }

    [PostgresFact]
    public async Task SharedSampleUuid_ResolvesToTheCurrentUsersSample()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var sample = await context.Samples.SingleAsync(s => s.Uuid == accounts.Alice.Sample.Uuid);

        Assert.Equal(accounts.Alice.Sample.Ciphertext, sample.Ciphertext);
    }

    [PostgresFact]
    public async Task JoinsAndRawSql_AreFilteredToo()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var joined = await (
            from sample in context.Samples
            join device in context.Devices on sample.UploadedByDevice equals device.Id
            select device.UserId).ToListAsync();
        var raw = await context.Samples.FromSql($"SELECT * FROM samples").ToListAsync();

        Assert.Equal([accounts.Alice.User.Id], joined);
        Assert.Equal(accounts.Alice.User.Id, Assert.Single(raw).UserId);
    }

    [PostgresFact]
    public async Task OneModel_ServesEachContextItsOwnUser()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var alice = accounts.Database.CreateContext(accounts.Alice.User.Id);
        await using var bob = accounts.Database.CreateContext(accounts.Bob.User.Id);

        // EF caches the model and compiled queries; the user id must stay a per-context parameter.
        Assert.Equal(accounts.Alice.Device.Id, (await alice.Devices.SingleAsync()).Id);
        Assert.Equal(accounts.Bob.Device.Id, (await bob.Devices.SingleAsync()).Id);
        Assert.Equal(accounts.Alice.Device.Id, (await alice.Devices.SingleAsync()).Id);
    }

    [PostgresFact]
    public async Task SetupToken_WithoutOwner_IsHiddenFromEveryFilteredQuery()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var anonymous = accounts.Database.CreateContext(null);
        anonymous.OneTimeTokens.Add(new()
        {
            IdHash = SyntheticAccount.Bytes(),
            Purpose = Entities.TokenPurpose.Setup,
            ExpiresAt = DateTimeOffset.UnixEpoch,
        });
        await anonymous.SaveChangesAsync();
        await using var alice = accounts.Database.CreateContext(accounts.Alice.User.Id);

        Assert.Empty(await anonymous.OneTimeTokens.ToListAsync());
        Assert.Equal(accounts.Alice.User.Id, Assert.Single(await alice.OneTimeTokens.ToListAsync()).UserId);
    }
}
