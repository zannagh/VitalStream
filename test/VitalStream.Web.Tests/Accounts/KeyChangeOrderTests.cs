// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>The order of locking and storing around key changes: unlocks that started before a change, and sign-outs during one.</summary>
[Trait("Db", "Postgres")]
public sealed class KeyChangeOrderTests
{
    [PostgresFact]
    public async Task GroupRotation_RefusesUnlocksThatStartedBefore_AndTheSessionKeepsTheNewKey()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, UnlockTests.Passphrase, KdfParameters.Floor);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockTests.UnlockAsync(browser, UnlockTests.Passphrase);
        var (stale, ticket) = await StaleKeyTests.ReadOldKeysAsync(host, userId, UnlockTests.Passphrase);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.False(vault.Store(Guid.NewGuid(), userId, stale, ticket));
        vault.EndUnlock(ticket);
        var session = vault.Sessions().Single();
        Assert.True(vault.TryUse(session, userId, k => k.Groups[TypeGroup.Vitals].Epoch, out var epoch));
        Assert.Equal(2, epoch);
    }

    [PostgresFact]
    public async Task SignOutDuringARotationConfirm_NeverLeavesTheSessionHoldingKeys()
    {
        await using var host = IdentityHost.Start();
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        for (var round = 0; round < 4; round++)
        {
            var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
            await UnlockTests.UnlockAsync(browser, passphrase);
            var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
            var session = await SessionIdAsync(host, userId, browser);

            var confirm = browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) });
            var signOut = browser.PostAsync("/auth/logout");
            await Task.WhenAll(confirm, signOut);

            Assert.False(vault.IsUnlocked(session, userId), $"round {round}: the signed-out session holds keys");
        }
    }

    [PostgresFact]
    public async Task SignOutDuringAnUnlock_NeverLeavesTheSessionHoldingKeys()
    {
        await using var host = IdentityHost.Start();
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, UnlockTests.Passphrase, KdfParameters.Floor);
        for (var round = 0; round < 6; round++)
        {
            using var browser = await IdentityFlows.SignedInAsync(host, userId);
            var session = await SessionIdAsync(host, userId, browser);

            var unlock = UnlockTests.UnlockAsync(browser, UnlockTests.Passphrase);
            var signOut = browser.PostAsync("/auth/logout");
            await Task.WhenAll(unlock, signOut);

            Assert.False(vault.IsUnlocked(session, userId), $"round {round}: the signed-out session holds keys");
        }
    }

    private static async Task<Guid> SessionIdAsync(IdentityHost host, Guid userId, Browser browser)
    {
        await using var context = host.Contexts.For(userId);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(browser.Session!));
        return await context.Sessions.Where(s => s.IdHash == hash).Select(s => s.Id).SingleAsync();
    }
}
