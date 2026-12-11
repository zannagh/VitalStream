// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class UnpairingTests
{
    [PostgresFact]
    public async Task WebUnpairing_NeedsAFreshPasskeySignIn_StopsTheCredential_AndRaisesANotice()
    {
        await using var host = IdentityHost.Start();
        var (userId, stale, _, phone) = await PairedWithPassphraseAsync(host);
        var (strangerId, _, _, _) = await PairedWithPassphraseAsync(host);
        var path = "/account/devices/" + phone.DeviceId;
        host.Clock.Advance(KeyVault.StepUpWindow + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);

        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var stranger = await IdentityFlows.SignedInAsync(host, strangerId);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(path)).StatusCode);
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
        var (_, browser, first) = await PairedAsync(host);
        using var second = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);

        var both = await Task.WhenAll(
            browser.DeleteAsync("/account/devices/" + first.DeviceId),
            second.SendAsync(HttpMethod.Delete, "/sync/v1/device"));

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
        var (userId, browser, first) = await PairedAsync(host);
        using var second = await SyntheticPhone.PairAsync(host, browser);
        Assert.Equal(HttpStatusCode.Accepted, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.Where(d => d.Id == second.DeviceId)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.ExpiresAt, host.Clock.GetUtcNow().AddMinutes(-1)));
        }

        Assert.Equal(HttpStatusCode.Conflict, (await first.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
    }
}
