// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Someone who can write the database but not read the key file cannot get an unlocked session or a phone into an
/// account: a passkey row they add signs nobody in; keys and a recovery wrap they plant (their own root key, identity key,
/// group keys) neither unlock nor recover, since the identity key is not the anchored one; pairing refuses a planted
/// identity key; a reset due only in the database resets nothing, and keys they wipe there cannot be set up anew.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyAnchorTests
{
    private const string AttackerPassphrase = "planted synthetic passphrase that is long enough";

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
    public async Task PlantedKeysAndRecoveryWrap_NeitherUnlockNorRecover_NorLetAPhonePair()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(browser, passphrase)).StatusCode);
        var code = await PlantAsync(host, userId, plantManifest: false);
        using var attacker = await IdentityFlows.SignedInAsync(host, userId);

        using var unlock = await UnlockTests.UnlockAsync(attacker, AttackerPassphrase);
        using var recover = await RecoverAsync(attacker, code, AttackerPassphrase);
        using var pairing = await browser.PostAsync("/account/devices/pairing");

        Assert.False(unlock.IsSuccessStatusCode);
        Assert.False(recover.IsSuccessStatusCode);
        Assert.False(pairing.IsSuccessStatusCode);
        await AssertNoDeviceAsync(host, userId);
    }

    [PostgresFact]
    public async Task PlantedKeysWithAManifestTheySigned_AreRefusedToo()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await SetUpAccountAsync(host);
        var code = await PlantAsync(host, userId, plantManifest: true);
        using var attacker = await IdentityFlows.SignedInAsync(host, userId);

        using var unlock = await UnlockTests.UnlockAsync(attacker, AttackerPassphrase);
        using var recover = await RecoverAsync(attacker, code, AttackerPassphrase);

        Assert.False(unlock.IsSuccessStatusCode);
        Assert.False(recover.IsSuccessStatusCode);
        await AssertNoDeviceAsync(host, userId);
    }

    [PostgresFact]
    public async Task ResetDueOnlyInTheDatabase_ResetsNothing_AndWipedKeysCannotBeSetUpAnew()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await SetUpAccountAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ResetDueAt, host.Clock.Now.AddDays(-4)));
        }

        await host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);
        Assert.NotNull((await UserAsync(host, userId)).IdentityPublicKey);

        // Wiping the keys in the database (as a reset would) does not let new keys be anchored.
        await using (var context = host.Contexts.For(userId))
        {
            await context.KeyWraps.ExecuteDeleteAsync();
            await context.GroupKeys.ExecuteDeleteAsync();
            await context.Users.ExecuteUpdateAsync(u => u
                .SetProperty(x => x.ResetDueAt, (DateTimeOffset?)null)
                .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
                .SetProperty(x => x.WrappedIdentityKey, (byte[]?)null)
                .SetProperty(x => x.Manifest, (byte[]?)null)
                .SetProperty(x => x.KeyEpoch, 2));
        }

        using var attacker = await IdentityFlows.SignedInAsync(host, userId);
        await Assert.ThrowsAnyAsync<Exception>(async () => await SetUpAsync(attacker));
        Assert.Null((await UserAsync(host, userId)).IdentityPublicKey);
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

    // Replaces the account's keys with a root key, identity key, group keys and recovery wrap of the attacker's own.
    private static async Task<string> PlantAsync(IdentityHost host, Guid userId, bool plantManifest)
    {
        var (rootKey, made, groups) = SyntheticKeys.Create(userId);
        using var owned = rootKey;
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var code = RecoveryCode.Create();
        var (recoveryId, passphraseId) = (Guid.NewGuid(), Guid.NewGuid());
        var recovery = RootKeyWraps.WrapWithRecoveryCode(rootKey, new WrapHeader(userId, recoveryId, 1), code);
        var phrase = RootKeyWraps.WrapWithPassphrase(rootKey, new WrapHeader(userId, passphraseId, 1), AttackerPassphrase, instance.Pepper, KdfParameters.Floor);
        await using var context = host.Contexts.For(userId);
        await context.KeyWraps.ExecuteDeleteAsync();
        await context.GroupKeys.ExecuteDeleteAsync();
        await context.Users.ExecuteUpdateAsync(u => u
            .SetProperty(x => x.IdentityPublicKey, made.IdentityPublicKey)
            .SetProperty(x => x.WrappedIdentityKey, made.WrappedIdentityKey)
            .SetProperty(x => x.KeyEpoch, 1));
        if (plantManifest)
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Manifest, made.Manifest));
        }

        context.GroupKeys.AddRange(groups);
        context.KeyWraps.Add(Wrap(userId, recoveryId, KeyWrapKind.Recovery, KdfPolicy.RecoveryJson, null, recovery));
        context.KeyWraps.Add(Wrap(userId, passphraseId, KeyWrapKind.Passphrase, KdfPolicy.ToJson(KdfParameters.Floor), instance.Pepper.Id, phrase));
        await context.SaveChangesAsync();
        return code.Format();
    }

    private static KeyWrap Wrap(Guid userId, Guid id, KeyWrapKind kind, string kdf, string? pepperId, WrappedKey wrapped) => new()
    {
        Id = id, UserId = userId, Kind = kind, KeyEpoch = 1, Kdf = kdf, PepperId = pepperId,
        Salt = wrapped.Salt, Nonce = wrapped.Nonce, Ciphertext = wrapped.Ciphertext,
    };

    private static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }

    private static async Task AssertNoDeviceAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.Devices.CountAsync());
        Assert.Equal(0, await context.OneTimeTokens.CountAsync(t => t.Purpose == TokenPurpose.Pairing));
    }
}
