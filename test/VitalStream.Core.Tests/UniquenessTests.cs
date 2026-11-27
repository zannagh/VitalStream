// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class UniquenessTests
{
    [PostgresFact]
    public async Task DeviceTokenHash_IsUniqueAcrossUsers()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var device = await context.Devices.SingleAsync();
        device.TokenHash = accounts.Bob.Device.TokenHash;

        await AssertDuplicateAsync(() => context.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task PendingDeviceTokenHash_IsUniqueAcrossUsers()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var hash = SyntheticAccount.Bytes();
        await using var bob = accounts.Database.CreateContext(accounts.Bob.User.Id);
        (await bob.Devices.SingleAsync()).PendingTokenHash = hash;
        await bob.SaveChangesAsync();
        await using var alice = accounts.Database.CreateContext(accounts.Alice.User.Id);
        (await alice.Devices.SingleAsync()).PendingTokenHash = hash;

        await AssertDuplicateAsync(() => alice.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task OnlyOneSetupToken_CanExist()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await AddSetupTokenAsync(accounts);

        await AssertDuplicateAsync(() => AddSetupTokenAsync(accounts));
    }

    [PostgresFact]
    public async Task OverlapAndChangeFeedQueries_HaveTheirIndexes()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(null);

        var indexes = await context.Database
            .SqlQuery<string>($"SELECT indexname AS \"Value\" FROM pg_indexes WHERE tablename = 'samples'")
            .ToListAsync();

        Assert.Contains("IX_samples_user_id_type_end_us", indexes);
        Assert.Contains("IX_samples_user_id_change_seq", indexes);
        Assert.Contains("IX_samples_deleted_at", indexes);
    }

    private static async Task AddSetupTokenAsync(TwoAccounts accounts)
    {
        await using var context = accounts.Database.CreateContext(null);
        context.OneTimeTokens.Add(new OneTimeToken
        {
            IdHash = SyntheticAccount.Bytes(), Purpose = TokenPurpose.Setup, ExpiresAt = DateTimeOffset.UnixEpoch,
        });
        await context.SaveChangesAsync();
    }

    private static async Task AssertDuplicateAsync(Func<Task> save)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(save);

        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }
}
