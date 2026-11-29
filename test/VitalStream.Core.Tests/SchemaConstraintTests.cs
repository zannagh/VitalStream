// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class SchemaConstraintTests
{
    [PostgresFact]
    public async Task SampleReferringToAnotherUsersDevice_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        sample.UploadedByDevice = accounts.Bob.Device.Id;

        await AssertRejectedAsync(accounts, sample, PostgresErrorCodes.ForeignKeyViolation);
    }

    [PostgresFact]
    public async Task SampleReferringToAnotherUsersDataKey_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        sample.DataKeyId = accounts.Bob.DataKey.Id;

        await AssertRejectedAsync(accounts, sample, PostgresErrorCodes.ForeignKeyViolation);
    }

    [PostgresFact]
    public async Task SampleNamingAnotherUsersCredential_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        sample.WriteCredentialId = accounts.Bob.Credential.Id;

        await AssertRejectedAsync(accounts, sample, PostgresErrorCodes.ForeignKeyViolation);
    }

    [PostgresFact]
    public async Task SampleOfAnotherGroupThanItsDataKey_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var sample = accounts.Alice.NewSample(Guid.NewGuid());
        sample.Group = TypeGroup.Sleep;

        await AssertRejectedAsync(accounts, sample, PostgresErrorCodes.ForeignKeyViolation);
    }

    [PostgresFact]
    public async Task CredentialWrapOfTheRootKey_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var wrap = new KeyWrap
        {
            Id = Guid.NewGuid(), UserId = accounts.Alice.User.Id, Kind = KeyWrapKind.Credential,
            CredentialId = accounts.Alice.Credential.Id, Kdf = "{}", Nonce = [], Ciphertext = [],
        };

        await AssertRejectedAsync(accounts, wrap, PostgresErrorCodes.CheckViolation);
    }

    [PostgresFact]
    public async Task WrapForARevokedCredential_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await RevokeAliceCredentialAsync(accounts);
        var wrap = new KeyWrap
        {
            Id = Guid.NewGuid(), UserId = accounts.Alice.User.Id, Kind = KeyWrapKind.Credential, Group = TypeGroup.Activity,
            GroupEpoch = 1, CredentialId = accounts.Alice.Credential.Id, Kdf = "{}", Nonce = [1], Ciphertext = [1],
        };

        await AssertRejectedAsync(accounts, wrap, PostgresErrorCodes.CheckViolation);
    }

    [PostgresFact]
    public async Task LeakedMarkOnALiveCredential_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => context.ApiCredentials
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedForCause, true)));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [PostgresFact]
    public async Task ChangingAWrapOfARevokedCredential_IsRejectedByTheDatabase()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await RevokeAliceCredentialAsync(accounts);
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => context.KeyWraps
            .Where(w => w.CredentialId == accounts.Alice.Credential.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(w => w.GroupEpoch, 7)));

        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
    }

    [PostgresFact]
    public async Task RejectedRow_DoesNotQuoteValuesInTheError()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var sample = accounts.Alice.NewSample(accounts.Alice.Sample.Uuid);
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Add(sample);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.DoesNotContain(sample.Uuid.ToString(), error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task DeletingAnAccount_RemovesAllItsRowsAndNoOthers()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Users.Remove(await context.Users.SingleAsync());
        await context.SaveChangesAsync();

        foreach (var entityType in context.Model.GetEntityTypes())
        {
            var remaining = await EntitySets.OwnersAsync(context, entityType, unfiltered: true);
            Assert.Equal([accounts.Bob.User.Id], remaining);
        }
    }

    // Marks Alice's credential revoked without touching its existing wrap (the database writer's view).
    private static async Task RevokeAliceCredentialAsync(TwoAccounts accounts)
    {
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        await context.ApiCredentials.ExecuteUpdateAsync(u => u.SetProperty(c => c.RevokedAt, DateTimeOffset.UtcNow));
    }

    private static async Task AssertRejectedAsync(TwoAccounts accounts, object row, string sqlState)
    {
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Add(row);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(sqlState, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }
}
