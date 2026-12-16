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
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.BrowserReaderFlows;
using static VitalStream.Web.Tests.Devices.PhoneAccounts;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>The reset of an account whose phone holds the keys: its chain, pin and browser readers go, and the anchor forgets them.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneResetTests
{
    [PostgresFact]
    public async Task Reset_RemovesTheChainPinAndReaders_AndSendsTheAccountBackToSetup()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone, owned, _) = await PhoneSetupFlows.ChainedAsync(host, Start(host));
        using var chain = owned;
        var run = chain.Run(2, Start(host));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, [.. run])).StatusCode);
        await RequestAsync(browser);
        using var reset = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, reset.StatusCode);

        host.Clock.Advance(AccountReset.Delay);
        await host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);

        await using (var context = host.Contexts.For(userId))
        {
            var user = await context.Users.AsNoTracking().SingleAsync();
            Assert.Null(user.PhonePin);
            Assert.Null(user.ResetDueAt);
            Assert.Equal(KeyAuthority.Phone, user.KeyAuthority);

            // The ready account goes back to awaiting its phone, which is unpaired.
            Assert.Equal(AccountState.AwaitingPhone, user.AccountState);
            Assert.Equal(0, await context.PhoneManifests.CountAsync());
            Assert.Equal(0, await context.BrowserReaderRequests.CountAsync());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().HoldsPhoneOptInWithoutManifest(userId));
    }

    [PostgresFact]
    public async Task PhoneAccountWithoutServerKeys_CanAskForAReset_AndCancelItFromThePhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await WithBrowserAsync(host);
        using var bare = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Conflict, bare.StatusCode);

        using var chain = new SyntheticPhoneChain(userId);
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, chain.Genesis(Start(host)))).StatusCode);
        using var asked = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);

        host.Clock.Advance(AccountReset.Delay);
        await host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);
        await using var context = host.Contexts.For(userId);
        Assert.NotNull(await context.Users.Select(u => u.PhonePin).SingleAsync());
        Assert.Equal(1, await context.PhoneManifests.CountAsync());
    }
}
