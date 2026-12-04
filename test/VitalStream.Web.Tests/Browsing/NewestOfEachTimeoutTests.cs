// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using VitalStream.Authentication.Browsing;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Browsing;

/// <summary>The newest sample of each type is read under the same time limit as the list of types.</summary>
[Trait("Db", "Postgres")]
public sealed class NewestOfEachTimeoutTests
{
    [PostgresFact]
    public async Task AReadThatTakesTooLong_IsEndedByTheDatabase()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _) = await PairedAsync(host);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var session = Assert.Single(vault.Sessions(), s => vault.IsUnlocked(s, userId));
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var browser = scope.ServiceProvider.GetRequiredService<SampleBrowser>();
        await using var blocker = new NpgsqlConnection(host.Database.ConnectionString);
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("LOCK TABLE samples IN ACCESS EXCLUSIVE MODE", blocker, transaction))
        {
            await command.ExecuteNonQueryAsync();
        }

        // Without the limit the read would wait for the lock until this gives up, with another exception.
        using var giveUp = new CancellationTokenSource(SampleBrowser.TypesTimeout * 4);

        await Assert.ThrowsAsync<TimeoutException>(
            () => browser.NewestOfEachAsync(userId, session, ["HKQuantityTypeIdentifierStepCount"], giveUp.Token));
    }
}
