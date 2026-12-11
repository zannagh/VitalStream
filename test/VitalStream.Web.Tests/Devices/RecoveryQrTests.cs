// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The recovery QR: a fresh passkey sign-in to mint its code, single use, 15 minutes, only the newest one works, and the
/// phone that enrols with it gets the recovery device's grant and nothing more.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class RecoveryQrTests
{
    [PostgresFact]
    public async Task RecoveryQr_HoldsServerAccountCodeAndQsk_AndNeedsAPasskeySignInAtMostTenMinutesOld()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, moved.UserId, SignInMethod.Apple);

        var qr = await RecoveryFlows.QrAsync(moved.Browser);
        using var byApple = await apple.PostAsync(RecoveryFlows.QrPath);
        host.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        using var stale = await moved.Browser.PostAsync(RecoveryFlows.QrPath);

        var queueSigning = host.Factory.Services.GetRequiredService<InstanceKeys>().QueueSigningPublicKey;
        Assert.Equal(1, qr.GetProperty("v").GetInt32());
        Assert.Equal(SetupQr.RecoveryType, qr.GetProperty("type").GetString());
        Assert.Equal(TestHost.PublicOrigin, qr.GetProperty("server").GetString());
        Assert.Equal(moved.UserId, qr.GetProperty("account").GetGuid());
        Assert.Equal(22, qr.GetProperty("code").GetString()!.Length);
        Assert.Equal(
            Convert.ToHexStringLower(SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, queueSigning)),
            qr.GetProperty("qsk").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, byApple.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
    }

    [PostgresFact]
    public async Task RecoveryCode_IsSingleUse_ARetryGetsItsDevice_WhichHoldsOnlyTheRecoveryGrant()
    {
        // With setup on, so the setup endpoint answers and must refuse a recovery code.
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var moved = await MovedWithClientsAsync(host);
        var code = await RecoveryFlows.CodeAsync(moved.Browser);
        using var phone = SyntheticPhone.Unenrolled(host);
        using var other = SyntheticPhone.Unenrolled(host);

        using var first = await phone.EnrolForRecoveryAsync(code);
        var deviceId = phone.DeviceId;
        using var retry = await phone.EnrolForRecoveryAsync(code);
        using var stolen = await other.EnrolForRecoveryAsync(code);
        using var asSetup = await other.EnrolForSetupAsync(await RecoveryFlows.CodeAsync(moved.Browser));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(deviceId, phone.DeviceId);
        Assert.Equal(HttpStatusCode.Forbidden, stolen.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, asSetup.StatusCode);
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        Assert.True(grants.IsRecovery(deviceId, moved.UserId));
        Assert.False(grants.IsSetupPhone(deviceId, moved.UserId));
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/sync/v1/recovery")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.GetAsync(GrantsPath)).StatusCode);
        await using var context = host.Contexts.For(moved.UserId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.RecoveryDeviceAdded && n.DeviceId == deviceId));
    }

    [PostgresFact]
    public async Task RecoveryCode_Expires_AndANewerOneEndsTheOlder()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var older = await RecoveryFlows.CodeAsync(moved.Browser);
        var newer = await RecoveryFlows.CodeAsync(moved.Browser);
        using var phone = SyntheticPhone.Unenrolled(host);

        using var replaced = await phone.EnrolForRecoveryAsync(older);
        host.Clock.Advance(PhoneSetupPolicy.CodeLifetime + TimeSpan.FromSeconds(1));
        using var expired = await phone.EnrolForRecoveryAsync(newer);
        using var signedIn = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using var current = await phone.EnrolForRecoveryAsync(await RecoveryFlows.CodeAsync(signedIn));

        Assert.Equal(HttpStatusCode.Forbidden, replaced.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }

    [PostgresFact]
    public async Task AnAccountInSetup_GetsNoRecoveryQr()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (_, browser) = await PhoneSetupFlows.OwnerAsync(host);

        using var refused = await browser.PostAsync(RecoveryFlows.QrPath);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }
}
