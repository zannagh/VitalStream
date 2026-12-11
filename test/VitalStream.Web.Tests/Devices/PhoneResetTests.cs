// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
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
    public async Task Reset_RemovesTheChainPinAndReaders_ThenGivesTheSignedNoManifest_AndANewGenesisNeedsANewOptIn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await WithBrowserAsync(host);
        using var chain = new SyntheticPhoneChain(userId);
        var run = chain.Run(2, Start(host));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, [.. run])).StatusCode);
        await RequestAsync(browser);
        var (rows, pin) = await ChainAsync(host, userId);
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

            // With phone setup off, the ready account stays ready, as before.
            Assert.Equal(AccountState.Ready, user.AccountState);
            Assert.Equal(0, await context.PhoneManifests.CountAsync());
            Assert.Equal(0, await context.BrowserReaderRequests.CountAsync());
        }

        var view = await (await phone.GetAsync(ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("manifest").ValueKind);
        await AssertChainAsync(phone, 0, 0);

        // The old chain put back into the database is never vouched for again, and takes no manifest after it.
        await PutBackAsync(host, userId, rows, pin);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await phone.GetAsync(ManifestRead)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostManifestsAsync(phone, chain.Next(run[1], 3, Start(host)))).StatusCode);
        await PutBackAsync(host, userId, [], null);

        // A new genesis only once an opt-in is recorded after the reset.
        using var fresh = new SyntheticPhoneChain(userId);
        var genesis = fresh.Genesis(Start(host));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostManifestsAsync(phone, genesis)).StatusCode);
        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().RecordPhoneOptIn(userId, host.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.OK, (await PostManifestsAsync(phone, genesis)).StatusCode);
        await AssertChainAsync(phone, 0, 1, genesis);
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

    private static async Task<(List<PhoneManifestRow> Rows, byte[]? Pin)> ChainAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return (await context.PhoneManifests.AsNoTracking().ToListAsync(), await context.Users.Select(u => u.PhonePin).SingleAsync());
    }

    private static async Task PutBackAsync(IdentityHost host, Guid userId, List<PhoneManifestRow> rows, byte[]? pin)
    {
        await using var context = host.Contexts.For(userId);
        await context.PhoneManifests.ExecuteDeleteAsync();
        context.PhoneManifests.AddRange(rows.Select(r => new PhoneManifestRow
        {
            UserId = r.UserId,
            Counter = r.Counter,
            Signed = r.Signed,
            Hash = SHA256.HashData(r.Signed),
            ReceivedAt = r.ReceivedAt,
        }));
        await context.SaveChangesAsync();
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.PhonePin, pin));
    }
}
