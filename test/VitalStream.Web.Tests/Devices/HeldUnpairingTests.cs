// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// An unpairing held back because the phone was the last canceller of a pending reset is completed by every path that
/// ends the reset, with the database written before the grant is withdrawn, so a failed attempt can simply be repeated.
/// </summary>
public sealed class HeldUnpairingTests
{
    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task KeyRotation_EndingTheReset_CompletesTheHeldBackUnpairing()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, _, phone) = await HeldBackAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);

        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = AccountSetupFlows.LastGroup(code) })).StatusCode);

        await AssertUnpairedAsync(host, userId, phone);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task Recovery_EndingTheReset_CompletesTheHeldBackUnpairing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, recoveryCode, phone) = await HeldBackAsync(host);
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);

        var newCode = await StartAsync(fresh, "/account/recover", new { recoveryCode, passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await fresh.PostAsync("/account/keys/confirm", new { lastGroup = AccountSetupFlows.LastGroup(newCode) })).StatusCode);

        await AssertUnpairedAsync(host, userId, phone);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task CarriedOutReset_CompletesTheHeldBackUnpairing()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);

        host.Clock.Advance(AccountReset.Delay);
        await host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);

        await AssertUnpairedAsync(host, userId, phone);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task FailedFirstAttempt_KeepsTheGrantHeldBack_AndTheRepeatCompletesItOnce()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        var unpairings = host.Factory.Services.GetRequiredService<HeldUnpairings>();
        await using (var outer = host.Contexts.For(userId))
        {
            // The database part runs, then the transaction rolls back (as on a lost connection or an EF retry).
            await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = host.Contexts.For(userId);
                await using var transaction = await context.Database.BeginTransactionAsync();
                await unpairings.MarkAsync(context, userId, host.Clock.Now, CancellationToken.None);
                await transaction.RollbackAsync();
            });
        }

        Assert.Null((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.True(Grants(host).IsUnpairPending(phone.DeviceId, userId));

        await unpairings.CompleteAsync(host.Contexts, userId, host.Clock.Now, CancellationToken.None);
        await unpairings.CompleteAsync(host.Contexts, userId, host.Clock.Now, CancellationToken.None);

        await AssertUnpairedAsync(host, userId, phone);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task PhoneWithoutAUsableGrant_DoesNotCountAsAnotherCanceller()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        using var other = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);

        // The other phone's row stays live in the database, but the grant file no longer names it: it cannot sign in.
        Grants(host).Withdraw(other.DeviceId, userId);

        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        Assert.Null((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
    }

    // An account with a pending reset whose only phone asked to be unpaired and was held back as the last canceller.
    private static async Task<(Guid UserId, Browser Browser, string Passphrase, string RecoveryCode, SyntheticPhone Phone)> HeldBackAsync(IdentityHost host)
    {
        var (userId, browser, passphrase, recoveryCode) = await SetUpAccountAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var phone = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        Assert.True(Grants(host).IsUnpairPending(phone.DeviceId, userId));
        return (userId, browser, passphrase, recoveryCode, phone);
    }

    private static async Task AssertUnpairedAsync(IdentityHost host, Guid userId, SyntheticPhone phone)
    {
        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.False(Grants(host).IsUnpairPending(phone.DeviceId, userId));
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeviceUnpaired && n.DeviceId == phone.DeviceId));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
    }

    private static DeviceGrants Grants(IdentityHost host) => host.Factory.Services.GetRequiredService<DeviceGrants>();
}
