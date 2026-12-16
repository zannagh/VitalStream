// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.PhoneRecovery;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.NoticeTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Unpairing a phone of an account whose phone holds the keys: from the web with a fresh passkey sign-in (a lost or stolen
/// phone; the phone that holds the keys is held instead, see <see cref="KeyPhoneUnpairTests"/>), or by the phone itself;
/// never the last phone that can cancel a pending reset.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class UnpairingTests
{
    [PostgresFact]
    public async Task WebUnpairing_NeedsAFreshPasskeySignIn_StopsTheCredential_AndRaisesANotice()
    {
        await using var host = IdentityHost.Start();
        var (userId, stale, _) = await PhoneSetupFlows.PairedAsync(host);
        using var phone = await SyntheticPhone.SeededAsync(host, userId);
        var (strangerId, _, strangerPhone) = await PhoneSetupFlows.PairedAsync(host);
        var path = "/account/devices/" + phone.DeviceId;
        host.Clock.Advance(RecoveryDevicePolicy.FreshSignIn + TimeSpan.FromSeconds(1));
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await apple.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);

        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var stranger = await IdentityFlows.SignedInAsync(host, strangerId);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync("/account/devices/" + strangerPhone.DeviceId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await strangerPhone.GetAsync("/sync/v1/notices")).StatusCode);

        browser.Origin = "https://attacker.test";
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync(path)).StatusCode);
        browser.Origin = TestHost.PublicOrigin;
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync(path)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeviceUnpaired"));
        Assert.NotNull((await DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
    }

    [PostgresFact]
    public async Task LastDevice_CannotBeUnpaired_WhileAResetIsPending_ButOneOfTwoCan()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, first) = await PhoneSetupFlows.PairedAsync(host);
        using var second = await SyntheticPhone.SeededAsync(host, userId);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);

        var both = await Task.WhenAll(
            first.SendAsync(HttpMethod.Delete, "/sync/v1/device"),
            browser.DeleteAsync("/account/devices/" + second.DeviceId));

        Assert.Single(both, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.Conflict);
        var remaining = both[0].StatusCode == HttpStatusCode.Conflict ? first : second;

        // Cancelling the reset completes the unpairing that was held back for it: the phone is unpaired and signs out.
        Assert.Equal(HttpStatusCode.NoContent, (await remaining.SendAsync(HttpMethod.Delete, "/sync/v1/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await remaining.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        Assert.Equal(["DeviceUnpaired", "DeviceUnpaired"], (await NoticeKindsAsync(browser)).Where(k => k == "DeviceUnpaired"));
    }

    [PostgresFact]
    public async Task ExpiredDevice_DoesNotCountAsACanceller()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, first) = await PhoneSetupFlows.PairedAsync(host);
        using var second = await SyntheticPhone.SeededAsync(host, userId);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.Where(d => d.Id == second.DeviceId)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.ExpiresAt, host.Clock.GetUtcNow().AddMinutes(-1)));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await first.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
    }
}
