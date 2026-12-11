// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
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
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);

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
        await RunWorkerAsync(host);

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

        // The reset has ended in the anchor (as a cancel records first), so completing goes ahead now.
        host.Factory.Services.GetRequiredService<ManifestAnchors>().CancelReset(userId);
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

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task LostCommitReply_ThenUnpairingUndoneInTheDatabase_PhoneIsRefused_AndTheNextTickCompletesIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var unpairings = host.Factory.Services.GetRequiredService<HeldUnpairings>();

        // The worker's attempt commits (keys gone, phone marked unpaired), but its reply is lost: nothing after the commit runs.
        anchors.BeginReset(userId);
        await using (var outer = host.Contexts.For(userId))
        {
            await outer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var context = host.Contexts.For(userId);
                await using var transaction = await context.Database.BeginTransactionAsync();
                await context.Users.ExecuteUpdateAsync(u => u
                    .SetProperty(x => x.ResetDueAt, (DateTimeOffset?)null)
                    .SetProperty(x => x.IdentityPublicKey, (byte[]?)null)
                    .SetProperty(x => x.WrappedIdentityKey, (byte[]?)null)
                    .SetProperty(x => x.Manifest, (byte[]?)null));
                await unpairings.MarkAsync(context, userId, host.Clock.Now, CancellationToken.None);
                await transaction.CommitAsync();
            });
        }

        // A database writer then makes the row live again.
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, (DateTimeOffset?)null));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
        await RunWorkerAsync(host);

        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.False(Grants(host).IsUnpairPending(phone.DeviceId, userId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task CancelWhoseDatabaseWriteFails_LeavesThePhoneRefused_AndTheNextTickCompletesIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        await using (var admin = host.Database.CreateContextWithoutRetries(null))
        {
            await admin.Database.ExecuteSqlRawAsync(
                """
                CREATE FUNCTION refuse_cancel() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'synthetic failure'; END $$;
                CREATE TRIGGER refuse_cancel BEFORE UPDATE OF reset_due_at ON users
                    FOR EACH ROW WHEN (OLD.reset_due_at IS NOT NULL AND NEW.reset_due_at IS NULL) EXECUTE FUNCTION refuse_cancel();
                """);
        }

        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var reset = scope.ServiceProvider.GetRequiredService<AccountReset>();
            await Assert.ThrowsAnyAsync<Exception>(() => reset.CancelAsync(userId, CancellationToken.None));
        }

        Assert.Null((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
        await RunWorkerAsync(host);

        await AssertUnpairedAsync(host, userId, phone);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task AnchorDoubtfulOrLost_SettlesNothing_AndTheCancellerSurvivesUntilItIsBack()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var sweep = host.Factory.Services.GetRequiredService<DeviceGrantSweep>();

        // As at a start that found the file missing (not yet checked), then as once it is marked lost.
        anchors.SetUnconfirmed(true);
        await RunWorkerAsync(host);
        await sweep.SweepOnceAsync(CancellationToken.None);
        anchors.SetUnconfirmed(false);
        anchors.MarkLost();
        await RunWorkerAsync(host);
        await sweep.SweepOnceAsync(CancellationToken.None);

        Assert.Null((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.True(Grants(host).IsUnpairPending(phone.DeviceId, userId));

        // The operator restores the anchor: the reset is still open and the held-back phone can still cancel it.
        File.Delete(host.AnchorFile + ".lost");
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task ResetRequestedWhileSettling_IsSeenUnderTheAccountLock_AndThePhoneIsLeftAlone()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        anchors.CancelReset(userId);

        // A reset request is in flight: it holds the account row while it records its intent in the anchor.
        await using var request = host.Database.CreateContextWithoutRetries(userId);
        await using var transaction = await request.Database.BeginTransactionAsync();
        await request.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {userId} FOR UPDATE").ToListAsync();
        var settling = host.Factory.Services.GetRequiredService<HeldUnpairings>()
            .SettleAsync(host.Contexts, host.Clock.Now, CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        anchors.IntendResetRequest(userId, host.Clock.Now);
        await transaction.CommitAsync();
        await settling;

        Assert.Null((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.True(Grants(host).IsUnpairPending(phone.DeviceId, userId));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task RowMarkedMeanwhileBySomeoneElse_GetsNoNoticeFromCompleting()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _, phone) = await HeldBackAsync(host);
        host.Factory.Services.GetRequiredService<ManifestAnchors>().CancelReset(userId);

        // Another writer marks the row unpaired and commits only after completing has started.
        await using var other = host.Database.CreateContextWithoutRetries(userId);
        await using var transaction = await other.Database.BeginTransactionAsync();
        await other.Database.ExecuteSqlAsync($"UPDATE devices SET revoked_at = now() WHERE id = {phone.DeviceId}");
        var completing = host.Factory.Services.GetRequiredService<HeldUnpairings>()
            .CompleteAsync(host.Contexts, userId, host.Clock.Now, CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        await transaction.CommitAsync();
        await completing;

        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.False(Grants(host).IsUnpairPending(phone.DeviceId, userId));
        await using var context = host.Contexts.For(userId);
        Assert.Equal(0, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeviceUnpaired && n.DeviceId == phone.DeviceId));
    }

    // An account with a pending reset whose only phone asked to be unpaired and was held back as the last canceller.
    private static async Task<(Guid UserId, Browser Browser, string Passphrase, string RecoveryCode, SyntheticPhone Phone)> HeldBackAsync(IdentityHost host)
    {
        var (userId, browser, passphrase, recoveryCode) = await SetUpAccountAsync(host);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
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

    private static Task RunWorkerAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);

    private static DeviceGrants Grants(IdentityHost host) => host.Factory.Services.GetRequiredService<DeviceGrants>();
}
