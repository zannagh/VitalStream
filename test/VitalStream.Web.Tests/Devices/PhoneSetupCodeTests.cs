// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneSetupAccountTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Setup codes: a fresh passkey sign-in to mint one, single use, 15 minutes, and only the newest one works.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupCodeTests
{
    [PostgresFact]
    public async Task SetupQr_HoldsServerAccountCodeAndTheQueueSigningKeysFingerprint()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);

        var qr = await PhoneSetupFlows.QrAsync(browser);

        var queueSigning = host.Factory.Services.GetRequiredService<InstanceKeys>().QueueSigningPublicKey;
        Assert.Equal(1, qr.GetProperty("v").GetInt32());
        Assert.Equal(SetupQr.Type, qr.GetProperty("type").GetString());
        Assert.Equal(TestHost.PublicOrigin, qr.GetProperty("server").GetString());
        Assert.Equal(userId, qr.GetProperty("account").GetGuid());
        Assert.Equal(22, qr.GetProperty("code").GetString()!.Length);
        Assert.Equal(
            Convert.ToHexStringLower(SigningKeys.Fingerprint(SigningKeys.QueueSigningRole, queueSigning)),
            qr.GetProperty("qsk").GetString());
    }

    [PostgresFact]
    public async Task SetupCode_NeedsAPasskeySignInAtMostTenMinutesOld()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);

        using var byApple = await apple.PostAsync("/account/setup/qr");
        host.Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        using var stale = await browser.PostAsync("/account/setup/qr");
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        using var again = await fresh.PostAsync("/account/setup/qr");

        Assert.Equal(HttpStatusCode.Forbidden, byApple.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [PostgresFact]
    public async Task SetupCode_IsSingleUse_ARetryOfThePhoneGetsItsDevice_AndTheAccountTakesNoOtherPhone()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var code = await PhoneSetupFlows.CodeAsync(browser);
        using var phone = SyntheticPhone.Unenrolled(host);
        using var other = SyntheticPhone.Unenrolled(host);

        using var first = await phone.EnrolForSetupAsync(code);
        var deviceId = phone.DeviceId;
        using var retry = await phone.EnrolForSetupAsync(code);
        using var stolen = await other.EnrolForSetupAsync(code);
        using var nextQr = await browser.PostAsync("/account/setup/qr");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(deviceId, phone.DeviceId);
        Assert.Equal(HttpStatusCode.Forbidden, stolen.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, nextQr.StatusCode);
        Assert.Equal(AccountState.PhonePaired, (await UserAsync(host, userId)).AccountState);
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        Assert.True(grants.IsSetupPhone(deviceId, userId));
        Assert.True(host.Factory.Services.GetRequiredService<ManifestAnchors>().HoldsNoManifest(userId));
    }

    [PostgresFact]
    public async Task SetupCode_Expires_AndANewerOneEndsTheOlder()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var older = await PhoneSetupFlows.CodeAsync(browser);
        var newer = await PhoneSetupFlows.CodeAsync(browser);
        using var phone = SyntheticPhone.Unenrolled(host);

        using var replaced = await phone.EnrolForSetupAsync(older);
        host.Clock.Advance(PhoneSetupPolicy.CodeLifetime + TimeSpan.FromSeconds(1));
        using var expired = await phone.EnrolForSetupAsync(newer);
        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        using var current = await phone.EnrolForSetupAsync(await PhoneSetupFlows.CodeAsync(signedIn));

        Assert.Equal(HttpStatusCode.Forbidden, replaced.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, expired.StatusCode);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }
}
