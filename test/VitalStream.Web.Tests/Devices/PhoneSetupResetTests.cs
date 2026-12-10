// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.ManifestAnchorsTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>A reset of an account that waits for its phone: its setup codes go, its opt-in stays, and setup can go on.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupResetTests
{
    [PostgresFact]
    public async Task Reset_DeletesTheSetupCodes_KeepsTheOptIn_AndANewCodeEnrolsThePhone()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var old = await PhoneSetupFlows.CodeAsync(browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ResetDueAt, host.Clock.GetUtcNow()));
        }

        await RunResetsAsync(host);

        await using (var context = host.Contexts.For(userId))
        {
            Assert.Null(await context.Users.Select(u => u.ResetDueAt).SingleAsync());
            Assert.Equal(0, await context.OneTimeTokens.CountAsync(t => t.Purpose == TokenPurpose.PhoneSetup));
        }

        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Assert.True(anchors.HoldsPhoneOptInWithoutManifest(userId));
        Assert.Null(anchors.Check(userId, Signed(userId, 1)));
        using var phone = SyntheticPhone.Unenrolled(host);
        using var stale = await phone.EnrolForSetupAsync(old);
        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        using var enrolled = await phone.EnrolForSetupAsync(await PhoneSetupFlows.CodeAsync(signedIn));
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, enrolled.StatusCode);
    }

    internal static Task RunResetsAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);
}
