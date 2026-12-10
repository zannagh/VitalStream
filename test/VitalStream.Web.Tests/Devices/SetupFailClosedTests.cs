// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>An account still in setup: its devices get the setup surface only, and no phone pairs with a pairing code.</summary>
[Trait("Db", "Postgres")]
public sealed class SetupFailClosedTests
{
    [PostgresFact]
    public async Task SetupPhoneWhoseGrantLostTheSetupMark_StillGetsOnlyTheSetupSurface()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        var device = await DeviceAsync(host, userId, phone.DeviceId);

        // As if the grant file had recorded an ordinary phone for it (a row inserted next to a forged grant looks the same).
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        grants.Grant(device.Id, userId, device.PublicKey);
        Assert.False(grants.IsSetupPhone(device.Id, userId));

        using var manifest = await phone.GetAsync("/sync/v1/manifest");
        using var batches = await phone.SendAsync(HttpMethod.Post, "/sync/v1/batches", body: new { });
        using var notices = await phone.GetAsync("/sync/v1/notices");

        Assert.Equal(HttpStatusCode.Forbidden, manifest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, batches.StatusCode);
        Assert.Equal(HttpStatusCode.OK, notices.StatusCode);
    }

    [PostgresFact]
    public async Task AccountNotReady_GetsNoPairingCode_AndAPairingCodeFromBeforeEnrolsNoPhone()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, paired) = await PairedAsync(host);
        var code = (await browser.PostForJsonAsync("/account/devices/pairing")).GetProperty("code").GetString()!;
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.AwaitingPhone));
        }

        using var pairing = await browser.PostAsync("/account/devices/pairing");
        using var phone = SyntheticPhone.Unenrolled(host);
        using var enrolled = await phone.EnrollAsync(code);
        using var already = await paired.GetAsync("/sync/v1/manifest");

        Assert.NotEqual(HttpStatusCode.OK, pairing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, enrolled.StatusCode);

        // A phone paired before is held to the setup surface too, while the row says the account is not ready.
        Assert.Equal(HttpStatusCode.Forbidden, already.StatusCode);
    }
}
