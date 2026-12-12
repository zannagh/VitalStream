// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>The order of locking and storing around key changes: keys read before a change are not stored after it.</summary>
[Trait("Db", "Postgres")]
public sealed class KeyChangeOrderTests
{
    [PostgresFact]
    public async Task GroupRotation_RefusesUnlocksThatStartedBefore_AndTheSessionKeepsTheNewKey()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, AccountSetupFlows.Passphrase, KdfParameters.Floor);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, AccountSetupFlows.Passphrase);
        var (stale, ticket) = await AccountSetupFlows.ReadOldKeysAsync(host, userId, AccountSetupFlows.Passphrase);

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/groups/vitals/rotate")).StatusCode);

        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.False(vault.Store(Guid.NewGuid(), userId, stale, ticket));
        vault.EndUnlock(ticket);
        var session = vault.Sessions().Single();
        Assert.True(vault.TryUse(session, userId, k => k.Groups[TypeGroup.Vitals].Epoch, out var epoch));
        Assert.Equal(2, epoch);
    }
}
