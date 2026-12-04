// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Accounts;

[Trait("Db", "Postgres")]
public sealed class UnlockTests
{
    internal const string Passphrase = "vq8 Lantern-orbit 3 fizzled ##mauve";

    [PostgresFact]
    public async Task Unlock_HoldsTheKeysForTheSession_UntilLockOrLogout()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountWithKeysAsync(host);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.Equal((false, false), await StateAsync(browser));

        Assert.Equal(HttpStatusCode.Forbidden, (await UnlockAsync(browser, Passphrase + "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, Passphrase)).StatusCode);
        Assert.Equal((true, true), await StateAsync(browser));
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal((true, false), await StateAsync(browser));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/lock")).StatusCode);
        Assert.Equal((false, false), await StateAsync(browser));
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, Passphrase)).StatusCode);
        Assert.Equal(1, vault.Count);
        await browser.PostAsync("/auth/logout");
        Assert.Equal(0, vault.Count);
        Assert.NotEqual(Guid.Empty, userId);
    }

    [PostgresFact]
    public async Task SessionEnd_ByRevokeOrInTheDatabase_EndsItsKeys()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountWithKeysAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        await UnlockAsync(browser, Passphrase);
        await UnlockAsync(other, Passphrase);
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var sessions = await (await browser.GetAsync("/auth/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        var otherId = sessions.EnumerateArray().Single(s => !s.GetProperty("current").GetBoolean()).GetProperty("id").GetGuid();

        await browser.DeleteAsync($"/auth/sessions/{otherId}");
        Assert.Equal(1, vault.Count);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Sessions.ExecuteDeleteAsync();
        }

        await host.Factory.Services.GetServices<IHostedService>().OfType<KeyVaultSweeper>().Single().SweepOnceAsync(CancellationToken.None);
        Assert.Equal(0, vault.Count);
    }

    [PostgresFact]
    public async Task WrongPassphrases_LockTheAccountForAWindow_EvenWhenSentAtOnce()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await AccountWithKeysAsync(host);

        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => UnlockAsync(browser, Passphrase + "x")));
        while ((await UnlockAsync(browser, Passphrase + "x")).StatusCode == HttpStatusCode.Forbidden)
        {
        }

        Assert.True(answers.Count(a => a.StatusCode == HttpStatusCode.Forbidden) <= 5);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await UnlockAsync(browser, Passphrase)).StatusCode);
        host.Clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, Passphrase)).StatusCode);
    }

    [PostgresFact]
    public async Task Unlock_IsRefusedWhileTheAccountsJobRuns_OrWhenNoSlotComesFree()
    {
        await using var host = IdentityHost.Start(services =>
            services.Replace(ServiceDescriptor.Singleton(new KdfQueue(TimeSpan.FromMilliseconds(300)))));
        var (userId, browser) = await AccountWithKeysAsync(host);
        var (_, stranger) = await AccountWithKeysAsync(host);
        var queue = host.Factory.Services.GetRequiredService<KdfQueue>();
        using var release = new ManualResetEventSlim();

        // The slots are held until this test says so, however slow the machine is; the limit only ends a broken run.
        bool Hold() => release.Wait(TimeSpan.FromMinutes(2));
        List<Task> held = [queue.RunAsync(userId, KdfJob.Unlock, Hold, CancellationToken.None)];
        try
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, (await UnlockAsync(browser, Passphrase)).StatusCode);
            held.AddRange(Enumerable.Range(0, KdfQueue.Slots - 1)
                .Select(_ => queue.RunAsync(Guid.NewGuid(), KdfJob.Unlock, Hold, CancellationToken.None)));

            using var waited = await UnlockAsync(stranger, Passphrase);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, waited.StatusCode);
            Assert.NotNull(waited.Headers.RetryAfter);
        }
        finally
        {
            release.Set();
            await Task.WhenAll(held);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(stranger, Passphrase)).StatusCode);
    }

    [PostgresFact]
    public async Task Unlock_RewrapsAWeakerWrapOnce_AndRefusesSwappedPublicKeys()
    {
        var stronger = KdfParameters.Floor with { Iterations = KdfParameters.Floor.Iterations + 1 };
        await using var host = IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton(new KdfPolicy(stronger))));
        var (userId, browser) = await AccountWithKeysAsync(host);
        var oldId = await WrapIdAsync(host, userId);

        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, Passphrase)).StatusCode);
        var newId = await WrapIdAsync(host, userId);
        Assert.NotEqual(oldId, newId);
        Assert.Equal(HttpStatusCode.NoContent, (await UnlockAsync(browser, Passphrase)).StatusCode);
        Assert.Equal(newId, await WrapIdAsync(host, userId));

        await using (var context = host.Contexts.For(userId))
        {
            var group = await context.GroupKeys.FirstAsync();
            group.PublicKey = SyntheticKeys.Create(userId).Groups[0].PublicKey;
            await context.SaveChangesAsync();
        }

        await browser.PostAsync("/account/lock");
        Assert.Equal(HttpStatusCode.Conflict, (await UnlockAsync(browser, Passphrase)).StatusCode);
        Assert.Equal((false, false), await StateAsync(browser));
    }

    [PostgresFact]
    public async Task Unlock_OfAnotherAccount_NeitherOpensNorShowsItsKeys()
    {
        await using var host = IdentityHost.Start();
        var (_, alice) = await AccountWithKeysAsync(host);
        var bobId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var bob = await IdentityFlows.SignedInAsync(host, bobId);
        await UnlockAsync(alice, Passphrase);

        Assert.Equal(HttpStatusCode.Conflict, (await UnlockAsync(bob, Passphrase)).StatusCode);
        Assert.Equal((false, false), await StateAsync(bob));
        using var anonymous = host.NewBrowser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await UnlockAsync(anonymous, Passphrase)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/account/unlock")).StatusCode);
    }

    [PostgresFact]
    public async Task WrapsOutOfTheKdfRange_AreRefusedWithoutCountingAsWrongGuesses()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountWithKeysAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            var wrap = await context.KeyWraps.SingleAsync();
            wrap.Kdf = """{"alg":"argon2id","m_kib":1024,"t":1,"p":1}""";
            await context.SaveChangesAsync();
        }

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 7; i++)
        {
            answers.Add((await UnlockAsync(browser, Passphrase)).StatusCode);
        }

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Conflict, a));
    }

    internal static async Task<(Guid UserId, Browser Browser)> AccountWithKeysAsync(IdentityHost host)
    {
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, Passphrase, KdfParameters.Floor);
        return (userId, await IdentityFlows.SignedInAsync(host, userId));
    }

    internal static Task<HttpResponseMessage> UnlockAsync(Browser browser, string passphrase) =>
        browser.PostAsync("/account/unlock", new { passphrase });

    private static async Task<(bool Unlocked, bool Recent)> StateAsync(Browser browser)
    {
        var state = await (await browser.GetAsync("/account/unlock")).Content.ReadFromJsonAsync<JsonElement>();
        return (state.GetProperty("unlocked").GetBoolean(), state.GetProperty("recentPassphrase").GetBoolean());
    }

    private static async Task<Guid> WrapIdAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.KeyWraps.Where(w => w.Kind == KeyWrapKind.Passphrase).Select(w => w.Id).SingleAsync();
    }
}
