// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Sync;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

[Trait("Db", "Postgres")]
public sealed class SyncApiTests
{
    [PostgresFact]
    public async Task SyncApi_IgnoresSessionCookies_AndNeedsNoOrigin()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PairedAsync(host);
        Assert.NotNull(browser.Session);

        // A browser with a live, unlocked session but no device credential gets nowhere, from any origin.
        browser.Origin = "https://attacker.test";
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/sync/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync("/sync/v1/device")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync("/account/devices/" + phone.DeviceId)).StatusCode);

        // The phone sends no Origin at all.
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task SyncApi_MatchesPathsIgnoringCase_AndRefusesBigOrUnauthenticatedBodiesBeforeReadingThem()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, phone) = await PairedAsync(host);
        browser.Origin = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/SYNC/v1/notices")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/Sync/V1/notices")).StatusCode);

        using var big = SyntheticPhone.Unenrolled(host);
        var oversized = new { code = new string('a', (int)SyncPaths.DefaultBodyLimit) };
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await big.EnrollAsync("unused", oversized)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.DeleteAsync("/sync/v1/reset")).StatusCode);
    }
}
