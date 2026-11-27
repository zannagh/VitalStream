// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Tests;

/// <summary>A database holding two accounts, Alice and Bob, whose samples share the same UUID.</summary>
public sealed class TwoAccounts : IDisposable
{
    private TwoAccounts()
    {
        var sampleUuid = Guid.NewGuid();
        Alice = new SyntheticAccount(sampleUuid);
        Bob = new SyntheticAccount(sampleUuid);
    }

    public PostgresTestDatabase Database { get; } = PostgresTestDatabase.Create();

    public SyntheticAccount Alice { get; }

    public SyntheticAccount Bob { get; }

    public static async Task<TwoAccounts> CreateAsync()
    {
        var accounts = new TwoAccounts();
        await accounts.Alice.SaveAsync(accounts.Database);
        await accounts.Bob.SaveAsync(accounts.Database);
        return accounts;
    }

    public void Dispose() => Database.Dispose();
}
