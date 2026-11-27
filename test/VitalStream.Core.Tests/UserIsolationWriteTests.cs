// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Tests;

[Trait("Db", "Postgres")]
public sealed class UserIsolationWriteTests
{
    [PostgresFact]
    public async Task BulkUpdateAndDelete_DoNotReachAnotherUsersRows()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        var bobId = accounts.Bob.User.Id;
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);

        var updated = await context.Samples.Where(s => s.UserId == bobId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Type, "changed"));
        var deleted = await context.Passkeys.Where(p => p.UserId == bobId).ExecuteDeleteAsync();

        Assert.Equal(0, updated);
        Assert.Equal(0, deleted);
    }

    [PostgresFact]
    public async Task AddingARowForAnotherUser_IsRefused()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Samples.Add(accounts.Bob.NewSample(Guid.NewGuid()));

        await Assert.ThrowsAsync<CrossUserWriteException>(() => context.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task ChangingAnAttachedRowOfAnotherUser_IsRefused()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Attach(accounts.Bob.Device);
        accounts.Bob.Device.RevokedAt = DateTimeOffset.UnixEpoch;

        Assert.Throws<CrossUserWriteException>(() => context.SaveChanges());
    }

    [PostgresFact]
    public async Task TakingOverAnAttachedRowByChangingItsOwner_IsRefusedBeforeAnySql()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var theirs = await context.Passkeys.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(p => p.UserId == accounts.Bob.User.Id);
        context.Attach(theirs);
        theirs.UserId = accounts.Alice.User.Id;

        // The UPDATE would say "WHERE user_id = Bob" and match: only the guard's look at the original owner stops this in
        // the app. The exception type proves it was the guard and not the database trigger behind it.
        await Assert.ThrowsAsync<CrossUserWriteException>(() => context.SaveChangesAsync());
    }

    [PostgresFact]
    public async Task ClaimingAnotherUsersRowByForgingTheOwner_ChangesNothing()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        var forged = new Passkey
        {
            Id = await PasskeyIdAsync(accounts, accounts.Bob), UserId = accounts.Alice.User.Id,
            CredentialId = SyntheticAccount.Bytes(), PublicKey = SyntheticAccount.Bytes(),
        };
        context.Passkeys.Update(forged);

        // The owner is part of the WHERE clause, so the forged update matches no row.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync());
        await using var bob = accounts.Database.CreateContext(accounts.Bob.User.Id);
        Assert.NotEqual(forged.PublicKey, (await bob.Passkeys.SingleAsync()).PublicKey);
    }

    [PostgresFact]
    public async Task DeletingAnotherUsersRowByForgingTheOwner_DeletesNothing()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(accounts.Alice.User.Id);
        context.Passkeys.Remove(new Passkey
        {
            Id = await PasskeyIdAsync(accounts, accounts.Bob), UserId = accounts.Alice.User.Id,
            CredentialId = [], PublicKey = [],
        });

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync());
        await using var bob = accounts.Database.CreateContext(accounts.Bob.User.Id);
        Assert.Equal(1, await bob.Passkeys.CountAsync());
    }

    [PostgresFact]
    public async Task SavingWithoutASignedInUser_IsRefused()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(null);
        context.Samples.Add(accounts.Alice.NewSample(Guid.NewGuid()));

        await Assert.ThrowsAsync<CrossUserWriteException>(() => context.SaveChangesAsync());
    }

    private static async Task<Guid> PasskeyIdAsync(TwoAccounts accounts, SyntheticAccount account)
    {
        await using var context = accounts.Database.CreateContext(account.User.Id);
        return (await context.Passkeys.SingleAsync()).Id;
    }
}
