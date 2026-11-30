// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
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

/// <summary>
/// Keys read before a full rotation must never be stored afterwards, and if a session held them anyway they must not
/// change anything: wrapping the old root key under a new passphrase, or sealing a group key under it, would lock the
/// owner out of the account.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class StaleKeyTests
{
    [PostgresFact]
    public async Task UnlockThatReadTheOldKeys_IsNotStored_AfterAFullRotation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        var (other, otherSession) = await OtherSessionAsync(host, userId, browser, passphrase);
        var (stale, ticket) = await ReadOldKeysAsync(host, userId, passphrase);

        var newCode = await RotateAsync(browser);

        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.False(vault.Store(otherSession, userId, stale, ticket));
        vault.EndUnlock(ticket);
        Assert.False(vault.IsUnlocked(otherSession, userId));
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(other, NewPassphrase)).StatusCode);
        Assert.NotEmpty(newCode);
    }

    [PostgresFact]
    public async Task StaleKeysHeldBySession_CannotChangeThePassphraseRotateAGroupOrRotateAgain()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _) = await SetUpAccountAsync(host);
        var (other, otherSession) = await OtherSessionAsync(host, userId, browser, passphrase);
        var (stale, ticket) = await ReadOldKeysAsync(host, userId, passphrase);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        vault.EndUnlock(ticket);
        var newCode = await RotateAsync(browser);

        // Forced in with a ticket taken after the rotation, as if the vault had let it through.
        Assert.True(vault.Store(otherSession, userId, stale, vault.BeginUnlock()));
        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsync("/account/groups/vitals/rotate")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ChangeAsync(other, NewPassphrase + " attacker")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsync("/account/keys/rotate", new { passphrase = NewPassphrase + " attacker" })).StatusCode);

        using var later = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockTests.UnlockAsync(later, NewPassphrase)).StatusCode);
        using var recovering = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.OK, (await RecoverAsync(recovering, newCode, NewPassphrase + " again")).StatusCode);
    }

    // What an unlock that started now would have read and opened, with its ticket.
    internal static async Task<(UnlockedKeys Keys, long Ticket)> ReadOldKeysAsync(IdentityHost host, Guid userId, string passphrase)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var instance = host.Factory.Services.GetRequiredService<InstanceKeys>();
        var ticket = vault.BeginUnlock();
        await using var context = host.Contexts.For(userId);
        var user = await context.Users.AsNoTracking().SingleAsync();
        var groups = await context.GroupKeys.AsNoTracking().ToListAsync();
        var wrap = await context.KeyWraps.AsNoTracking().SingleAsync(w => w.Kind == KeyWrapKind.Passphrase);
        Assert.True(RootKeyWraps.TryUnwrapWithPassphrase(
            new WrapHeader(userId, wrap.Id, wrap.KeyEpoch),
            passphrase,
            KdfPolicy.FromJson(wrap.Kdf)!,
            instance.Pepper,
            new WrappedKey(wrap.Salt, wrap.Nonce, wrap.Ciphertext),
            out var rootKey));
        return (UnlockedKeys.Open(rootKey, user, groups, SyntheticKeys.Anchors()), ticket);
    }

    private static async Task<string> RotateAsync(Browser browser)
    {
        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) })).StatusCode);
        return code;
    }

    // Another session of the account, unlocked once to learn its id, then locked again.
    private static async Task<(Browser Browser, Guid Session)> OtherSessionAsync(IdentityHost host, Guid userId, Browser browser, string passphrase)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var mine = vault.Sessions().ToHashSet();
        await UnlockTests.UnlockAsync(other, passphrase);
        var session = vault.Sessions().Single(s => !mine.Contains(s));
        vault.Lock(session);
        return (other, session);
    }
}
