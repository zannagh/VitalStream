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
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;
using static VitalStream.Web.Tests.Devices.PhoneSetupAccountTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>Setup that fails half-way can go on: the same request again, or a new QR once the phone has gone quiet.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupRetryTests
{
    [PostgresFact]
    public async Task FailureBeforeTheCommit_LeavesTheSetupGrant_AndTheSameRequestSucceedsAfterwards()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        var body = PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host)));
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();

        // The anchor refuses the proposal after everything else was written in the transaction.
        host.Factory.Services.GetRequiredService<ManifestAnchors>().MarkLost();
        using var failed = await PhoneSetupFlows.CompleteAsync(phone, body);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.True(grants.IsSetupPhone(phone.DeviceId, userId));
        Assert.Equal(AccountState.PhonePaired, (await UserAsync(host, userId)).AccountState);

        File.Delete(host.AnchorFile + ".lost");
        using var retried = await PhoneSetupFlows.CompleteAsync(phone, body);

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.False(grants.IsSetupPhone(phone.DeviceId, userId));
        Assert.Equal(AccountState.Ready, (await UserAsync(host, userId)).AccountState);
    }

    [PostgresFact]
    public async Task CommittedButNotPromoted_IsPromotedByTheRetry()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        var body = PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host)));
        (await PhoneSetupFlows.CompleteAsync(phone, body)).EnsureSuccessStatusCode();

        // As if the server stopped between the commit and the promotion.
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        var device = await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId);
        grants.GrantSetupPhone(device.Id, userId, device.PublicKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);

        using var retried = await PhoneSetupFlows.CompleteAsync(phone, body);

        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.False(grants.IsSetupPhone(phone.DeviceId, userId));
        Assert.NotEqual(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task LostReply_ThePhonesManifestRead_PromotesIt()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, phone, _) = await CompletedButNotPromotedAsync(host);

        using var read = await phone.GetAsync(PhoneAccounts.ManifestRead);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.False(host.Factory.Services.GetRequiredService<DeviceGrants>().IsSetupPhone(phone.DeviceId, userId));
        Assert.NotEqual(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
    }

    [PostgresFact]
    public async Task LostReply_AnyCompleteFromThePinnedPhone_PromotesIt_AndAnotherPhoneGetsNothing()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, phone, chain) = await CompletedButNotPromotedAsync(host);

        // A new signature over the same genesis is other bytes, and an empty body carries none: both get the stored head.
        using var resigned = await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host) + 1)));
        using var empty = await PhoneSetupFlows.CompleteAsync(phone, new { });

        Assert.Equal(HttpStatusCode.OK, resigned.StatusCode);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.False(host.Factory.Services.GetRequiredService<DeviceGrants>().IsSetupPhone(phone.DeviceId, userId));
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.PhoneManifests.CountAsync());
    }

    [PostgresFact]
    public async Task PairedAccountWithoutALivePhone_GetsANewCode_AtOnce()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var gone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, host.Clock.GetUtcNow()));
        }

        using var issued = await browser.PostAsync("/account/setup/qr");

        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Equal(AccountState.AwaitingPhone, (await UserAsync(host, userId)).AccountState);
    }

    [PostgresFact]
    public async Task PhoneQuietForAnHour_IsUnpairedByANewQr_AndAnotherPhoneEnrols()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var quiet = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var tooEarly = await browser.PostAsync("/account/setup/qr");

        host.Clock.Advance(PhoneSetupPolicy.StalePhoneAfter + TimeSpan.FromSeconds(1));
        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        var code = await PhoneSetupFlows.CodeAsync(signedIn);
        using var other = SyntheticPhone.Unenrolled(host);
        using var enrolled = await other.EnrolForSetupAsync(code);

        Assert.Equal(HttpStatusCode.Conflict, tooEarly.StatusCode);
        Assert.Equal(HttpStatusCode.OK, enrolled.StatusCode);
        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, quiet.DeviceId)).RevokedAt);
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        Assert.False(grants.IsSetupPhone(quiet.DeviceId, userId));
        Assert.True(grants.IsSetupPhone(other.DeviceId, userId));
        Assert.Equal(HttpStatusCode.Unauthorized, (await quiet.GetAsync("/sync/v1/notices")).StatusCode);
    }

    [PostgresFact]
    public async Task ConsentOfAnOlderVersion_GetsNoCode_UntilTheCurrentOneIsGiven()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ConsentVersion, "older-version"));
        }

        using var refused = await browser.PostAsync("/account/setup/qr");
        await PhoneSetupFlows.ConsentAsync(browser);
        using var issued = await browser.PostAsync("/account/setup/qr");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
    }

    // A setup that committed, with the phone's grant put back to a setup grant, as if the server stopped before promoting.
    private static async Task<(Guid UserId, SyntheticPhone Phone, SyntheticPhoneChain Chain)> CompletedButNotPromotedAsync(IdentityHost host)
    {
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        (await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))))).EnsureSuccessStatusCode();
        var device = await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId);
        host.Factory.Services.GetRequiredService<DeviceGrants>().GrantSetupPhone(device.Id, userId, device.PublicKey);
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/manifest")).StatusCode);
        return (userId, phone, chain);
    }
}
