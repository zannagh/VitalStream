// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The device grant file outside the database: written at pairing, removed at unpairing, suspended by a reset and
/// resumed by the owner's confirmation only for the key the phone enrolled with.
/// </summary>
public sealed class DeviceGrantTests
{
    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task Pairing_RecordsTheKey_AndUnpairingRemovesIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var grants = Grants(host);
        var device = await DeviceAsync(host, userId, phone.DeviceId);

        Assert.True(grants.Allows(device));
        Assert.False(grants.Allows(device.Id, Guid.NewGuid(), device.PublicKey));
        Assert.False(grants.Allows(device.Id, userId, new byte[32]));
        Assert.True(Restarted(host).Allows(device));

        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);

        Assert.False(grants.Allows(device));
        Assert.False(Restarted(host).Allows(device));
        _ = browser;
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task UnpairingARowHiddenOrAlreadyMarkedInTheDatabase_StillRemovesTheGrant()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, phone) = await PairedWithPassphraseAsync(host);
        var device = await DeviceAsync(host, userId, phone.DeviceId);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, host.Clock.Now));
        }

        await Accounts.AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);

        Assert.False(Grants(host).Allows(device));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task PhoneTheGrantFileDoesNotName_SignsInNowhere_ButASuspendedOneStillDoes()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var grants = Grants(host);

        grants.SuspendAccount(userId);
        using var suspended = await phone.GetAsync("/sync/v1/notices");
        grants.Withdraw(phone.DeviceId, userId);
        using var withdrawn = await phone.GetAsync("/sync/v1/notices");
        using var reset = await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset");

        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, withdrawn.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, reset.StatusCode);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task UnpairingRefusedForTheLastCanceller_LeavesItOnlyTheResetToCancel_ThenWithdrawsTheGrant()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var device = await DeviceAsync(host, userId, phone.DeviceId);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);

        using var refused = await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device");
        using var notices = await phone.GetAsync("/sync/v1/notices");
        Assert.Null((await DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        using var cancel = await phone.SendAsync(HttpMethod.Delete, "/sync/v1/reset");
        using var after = await phone.GetAsync("/sync/v1/notices");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.NotNull((await DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.False(Grants(host).Allows(device));
        Assert.Equal(HttpStatusCode.Forbidden, notices.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task HeldBackUnpairing_IsNeverResumedByConfirmingThePhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PairedAsync(host);
        var device = await DeviceAsync(host, userId, phone.DeviceId);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            // A database writer marks the stolen phone as waiting for its owner's confirmation.
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        using var confirm = await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm");
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DeviceConfirmation>().ConfirmAsync(userId, phone.DeviceId, CancellationToken.None);
        }

        Assert.Equal(HttpStatusCode.Forbidden, confirm.StatusCode);
        Assert.False(Grants(host).Allows(device));
        Assert.True(Grants(host).IsUnpairPending(device.Id, userId));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task Reset_Suspends_AndConfirmationResumesOnlyTheEnrolledKey()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (otherUser, _, swapped) = await PairedAsync(host);
        var grants = Grants(host);
        var device = await DeviceAsync(host, userId, phone.DeviceId);
        var other = await DeviceAsync(host, otherUser, swapped.DeviceId);
        grants.SuspendAccount(userId);
        grants.SuspendAccount(otherUser);
        await NeedsReconfirmAsync(host, userId, null);
        await NeedsReconfirmAsync(host, otherUser, new byte[32].Select((_, i) => (byte)(i + 9)).ToArray());

        Assert.False(grants.Allows(device));
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);

        // The grant file names that phone with its enrolled key only, so with its key swapped it cannot even sign in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await swapped.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);

        Assert.True(grants.Allows(device));
        Assert.False(grants.Allows(other));
        Assert.False(grants.Allows(await DeviceAsync(host, otherUser, swapped.DeviceId)));
    }

    [Fact]
    public void MissingFile_GrantsNothing()
    {
        var path = Path.Combine(Path.GetTempPath(), "vitalstream-device-grants-" + Guid.NewGuid().ToString("N") + ".json");
        var grants = new DeviceGrants(Options.Create(new InstanceKeyOptions { DeviceGrantFile = path }), TimeProvider.System);
        var (device, user, key) = (Guid.NewGuid(), Guid.NewGuid(), new byte[32]);
        grants.Grant(device, user, key);
        File.Delete(path);

        Assert.False(new DeviceGrants(Options.Create(new InstanceKeyOptions { DeviceGrantFile = path }), TimeProvider.System).Allows(device, user, key));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task Sweep_DropsGrantsOfUnpairedLongExpiredOrNeverEnrolledPhones_AndKeepsLiveAndFreshOnes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, live) = await PairedAsync(host);
        using var unpaired = await SyntheticPhone.PairAsync(host, browser);
        using var expired = await SyntheticPhone.PairAsync(host, browser);
        var grants = Grants(host);
        var neverEnrolled = Guid.NewGuid();
        grants.Grant(neverEnrolled, userId, new byte[32]);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.Where(d => d.Id == unpaired.DeviceId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, host.Clock.Now));
            await context.Devices.Where(d => d.Id == expired.DeviceId)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.ExpiresAt, host.Clock.Now - DeviceGrantSweep.ExpiryGrace));
        }

        var sweep = host.Factory.Services.GetRequiredService<DeviceGrantSweep>();
        await sweep.SweepOnceAsync(CancellationToken.None);
        Assert.True(grants.Allows(neverEnrolled, userId, new byte[32]));
        host.Clock.Now += DeviceGrantSweep.Settle + TimeSpan.FromSeconds(1);
        await sweep.SweepOnceAsync(CancellationToken.None);

        Assert.True(grants.Allows(await DeviceAsync(host, userId, live.DeviceId)));
        Assert.False(grants.Allows(await DeviceAsync(host, userId, unpaired.DeviceId)));
        Assert.False(grants.Allows(await DeviceAsync(host, userId, expired.DeviceId)));
        Assert.False(grants.Allows(neverEnrolled, userId, new byte[32]));
    }

    [Fact]
    public void GrantFile_IsWrittenOwnerOnly_AndLeavesNoTemporaryFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "vitalstream-device-grants-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "device-grants.json");
        var grants = new DeviceGrants(Options.Create(new InstanceKeyOptions { DeviceGrantFile = path }), TimeProvider.System);

        grants.Grant(Guid.NewGuid(), Guid.NewGuid(), new byte[32]);
        grants.Grant(Guid.NewGuid(), Guid.NewGuid(), new byte[32]);

        Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        File.Delete(path);
        Directory.Delete(directory);
    }

    private static DeviceGrants Grants(IdentityHost host) => host.Factory.Services.GetRequiredService<DeviceGrants>();

    private static DeviceGrants Restarted(IdentityHost host) =>
        new(Options.Create(new InstanceKeyOptions { DeviceGrantFile = host.DeviceGrantFile }), TimeProvider.System);

    // Marks the account's phones as needing confirmation, as a reset does, and optionally swaps the stored key.
    private static async Task NeedsReconfirmAsync(IdentityHost host, Guid userId, byte[]? key)
    {
        await using var context = host.Contexts.For(userId);
        await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        if (key is not null)
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PublicKey, key));
        }
    }
}
