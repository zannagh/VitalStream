// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Someone who can write the database but not read the key file cannot get an unlocked session or a phone into an
/// account: a passkey row they add signs nobody in, a device row they add signs in nowhere, and a reset due only in the
/// database resets nothing.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyAnchorTests
{
    [PostgresFact]
    public async Task PlantedPasskeyRow_SignsNobodyIn_ButATaggedOneDoes()
    {
        await using var host = IdentityHost.Start();
        await host.Factory.Services.GetRequiredService<RowTagUpgrade>().RunOnceAsync(CancellationToken.None);
        using var owner = new SoftwareAuthenticator();
        var userId = await PasskeyFlows.SeedAccountAsync(host, owner);
        using var attacker = new SoftwareAuthenticator();
        await PasskeyFlows.AddPasskeyAsync(host, userId, attacker, tagged: false);

        using var refused = await PasskeyFlows.LoginAsync(host.NewBrowser(), attacker);
        using var accepted = await PasskeyFlows.LoginAsync(host.NewBrowser(), owner);

        Assert.False(refused.IsSuccessStatusCode);
        Assert.True(accepted.IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task UntaggedRowsFromBeforeTheUpgrade_AreTaggedOnce_AndNeverAgain()
    {
        // The test host starts without an anchor file, so tagging rows of existing accounts needs the operator's flag.
        await using var host = IdentityHost.Start(("VitalStream:Keys:RetagSignInRows", "true"));
        var upgrade = host.Factory.Services.GetRequiredService<RowTagUpgrade>();
        await upgrade.RunOnceAsync(CancellationToken.None);
        File.Delete(upgrade.MarkerPath);
        using var early = new SoftwareAuthenticator();
        var userId = await PasskeyFlows.SeedAccountAsync(host, early, tagged: false);

        Assert.True(await upgrade.RunOnceAsync(CancellationToken.None));
        using var late = new SoftwareAuthenticator();
        await PasskeyFlows.AddPasskeyAsync(host, userId, late, tagged: false);
        Assert.False(await upgrade.RunOnceAsync(CancellationToken.None));

        Assert.True((await PasskeyFlows.LoginAsync(host.NewBrowser(), early)).IsSuccessStatusCode);
        Assert.False((await PasskeyFlows.LoginAsync(host.NewBrowser(), late)).IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task WithoutAnAnchorFileAtStart_TheUpgradeTagsNoRowsOfExistingAccounts()
    {
        await using var host = IdentityHost.Start();
        var upgrade = host.Factory.Services.GetRequiredService<RowTagUpgrade>();
        await upgrade.RunOnceAsync(CancellationToken.None);
        File.Delete(upgrade.MarkerPath);
        using var planted = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host, planted, tagged: false);

        Assert.False(await upgrade.RunOnceAsync(CancellationToken.None));
        Assert.False(File.Exists(upgrade.MarkerPath));
        Assert.False((await PasskeyFlows.LoginAsync(host.NewBrowser(), planted)).IsSuccessStatusCode);
    }

    [PostgresFact]
    public async Task ResetDueOnlyInTheDatabase_ResetsNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await SetUpAccountAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ResetDueAt, host.Clock.Now.AddDays(-4)));
        }

        await host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);
        Assert.NotNull((await UserAsync(host, userId)).IdentityPublicKey);
    }

    [PostgresFact]
    public async Task DeviceRowPlantedWithASecretItKnows_CannotActAsAPhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await SetUpAccountAsync(host);
        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(Authentication.Devices.DeviceCredential.SecretBytes);
        var deviceId = Guid.NewGuid();
        await using (var context = host.Contexts.For(userId))
        {
            context.Devices.Add(new Device
            {
                Id = deviceId, UserId = userId, Model = "Planted", OsVersion = "0", PublicKey = new byte[32],
                TokenHash = Authentication.Devices.DeviceCredential.Hash(secret), CreatedAt = host.Clock.Now, ExpiresAt = host.Clock.Now.AddDays(30),
            });
            await context.SaveChangesAsync();
        }

        using var client = host.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/sync/v1/notices");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Authentication.Devices.DeviceCredential.Format(deviceId, secret));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }
}
