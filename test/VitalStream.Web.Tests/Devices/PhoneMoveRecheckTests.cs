// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// What lands around the move: a webhook or context rows made after the handoff stop the switch, and a credential,
/// passphrase change or rotation that reaches the account's row lock after the move is refused there.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneMoveRecheckTests
{
    [PostgresFact]
    public async Task AWebhookMadeAfterTheHandoffIsPaused_AndContextRowsMadeAfterItStopTheSwitch()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, phone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, userId);
        await host.Factory.Services.GetRequiredService<ManifestAnchors>().StartCheck;
        var change2 = await HandedOffAsync(host, userId, browser, phone);
        var (hookId, _) = await WebhookFlows.CreatedAsync(browser);
        using (var done = await phone.SendAsync(HttpMethod.Post, Complete, body: change2))
        {
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        }

        var (hook, credential) = await WebhookFlows.RowsAsync(host, userId, hookId);
        Assert.Equal(WebhookState.Paused, hook.State);
        Assert.NotNull(credential.PausedAt);

        var (otherId, otherBrowser, _, otherPhone) = await PairedWithPassphraseAsync(host);
        AllowMove(host, otherId);
        var otherChange2 = await HandedOffAsync(host, otherId, otherBrowser, otherPhone);
        await AddLocationRowAsync(host, otherId, otherPhone.DeviceId);
        await AssertRefusedAsync(await otherPhone.SendAsync(HttpMethod.Post, Complete, body: otherChange2), "ContextRows");
    }

    [PostgresFact]
    public async Task CredentialOrPassphraseChange_ReachingTheLockAfterTheMove_IsRefusedThere()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await PairedWithPassphraseAsync(host);
        var credential = new
        {
            name = "Synthetic", readGroups = new[] { "activity" }, readsOwnWrites = false, publicKey = ReceiverKey.PublicText,
        };

        using (var issued = await MovedWhileHeldAsync(host, userId, () => browser.PostAsync("/account/credentials", credential)))
        {
            Assert.False(issued.IsSuccessStatusCode);
        }

        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(0, await context.ApiCredentials.CountAsync());
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Server));
        }

        var wrapBefore = await PassphraseWrapAsync(host, userId);
        using (var changed = await MovedWhileHeldAsync(host, userId, () => ChangeAsync(browser, NewPassphrase)))
        {
            Assert.NotEqual(HttpStatusCode.NoContent, changed.StatusCode);
        }

        Assert.Equal(wrapBefore, await PassphraseWrapAsync(host, userId));
    }

    [PostgresFact]
    public async Task RotationPreparedBeforeTheMove_IsRefusedWithAReason_AndRestoresNothing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await PairedWithPassphraseAsync(host);
        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Phone));
        }

        var (manifest, counter) = await ServerManifestAsync(host, userId);
        using var confirmed = await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) });

        Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
        var answer = await confirmed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("MovedToPhone", answer.GetProperty("reason").GetString());
        var (after, afterCounter) = await ServerManifestAsync(host, userId);
        Assert.Equal(manifest, after);
        Assert.Equal(counter, afterCounter);
    }

    private static async Task<object> HandedOffAsync(IdentityHost host, Guid userId, Browser browser, SyntheticPhone phone)
    {
        var (old, counter) = await ServerManifestAsync(host, userId);
        var (moveId, code) = await StartAsync(browser);
        using var oneTime = Key.Create(KeyAgreementAlgorithm.X25519);
        using var handed = await HandOffAsync(phone, moveId, code, oneTime);
        Assert.Equal(HttpStatusCode.OK, handed.StatusCode);
        var (seed, _) = Open(await handed.Content.ReadFromJsonAsync<JsonElement>(), oneTime, userId, moveId, old, counter);
        return Change2(moveId, userId, old, seed, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
    }

    // The account turns to phone keys in a transaction that holds its row while the request runs: the request read the
    // account before, so it gets as far as the row lock, and finds the account moved once it has the lock.
    private static async Task<HttpResponseMessage> MovedWhileHeldAsync(
        IdentityHost host,
        Guid userId,
        Func<Task<HttpResponseMessage>> request)
    {
        await using var holder = host.Contexts.For(userId);

        // Once, never retried: the request is sent inside.
        return await holder.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await holder.Database.BeginTransactionAsync();
            await holder.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Phone));
            var pending = request();
            await WaitForLockAsync(host, pending);
            Assert.False(pending.IsCompleted, "The request should wait for the account's row lock.");
            await transaction.CommitAsync();
            return await pending;
        });
    }

    private static async Task WaitForLockAsync(IdentityHost host, Task pending)
    {
        await using var watcher = host.Contexts.For(null);
        for (var tries = 0; tries < 200 && !pending.IsCompleted; tries++)
        {
            var waiting = await watcher.Database
                .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_stat_activity WHERE wait_event_type = 'Lock'""")
                .SingleAsync();
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(50);
        }
    }

    private static async Task<Guid?> PassphraseWrapAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.KeyWraps
            .Where(w => w.Kind == KeyWrapKind.Passphrase)
            .Select(w => (Guid?)w.Id)
            .SingleOrDefaultAsync();
    }
}
