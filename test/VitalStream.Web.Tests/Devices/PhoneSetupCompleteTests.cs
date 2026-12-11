// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Devices;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneManifestChainTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>POST /sync/v1/setup/complete</c>: the setup phone's genesis, seals and recovery seal make the account ready.</summary>
[Trait("Db", "Postgres")]
public sealed class PhoneSetupCompleteTests
{
    [PostgresFact]
    public async Task Complete_StoresEverythingInOneStep_MakesTheAccountReady_AndThePhoneAnOrdinaryOne()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        var body = PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host)));
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/phone-manifest/chain")).StatusCode);

        using var completed = await PhoneSetupFlows.CompleteAsync(phone, body);
        using var retried = await PhoneSetupFlows.CompleteAsync(phone, body);

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            var user = await context.Users.AsNoTracking().SingleAsync();
            Assert.Equal(AccountState.Ready, user.AccountState);
            Assert.NotNull(user.PhonePin);
            Assert.Null(user.Manifest);
            Assert.Equal(1, await context.PhoneManifests.CountAsync());
            Assert.Equal(chain.Groups.Count + 1, await context.PhoneKeySeals.CountAsync(s => !s.IsRecovery));
            Assert.Equal(1, await context.PhoneKeySeals.CountAsync(s => s.IsRecovery && s.Verifier != null));
            var groups = await context.GroupKeys.AsNoTracking().ToListAsync();
            Assert.Equal(chain.Groups.Count, groups.Count);
            Assert.All(groups, g => Assert.Empty(g.WrappedPrivateKey));
            Assert.All(chain.Groups, listed => Assert.Contains(groups, g => g.PublicKey.AsSpan().SequenceEqual(listed.PublicKey) && g.GroupEpoch == 1));
        }

        Assert.False(host.Factory.Services.GetRequiredService<DeviceGrants>().IsSetupPhone(phone.DeviceId, userId));
        var manifest = await (await phone.GetAsync(PhoneAccounts.ManifestRead)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.String, manifest.GetProperty("manifest").ValueKind);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await phone.GetAsync("/sync/v1/phone-manifest/chain")).StatusCode);
    }

    [PostgresFact]
    public async Task Complete_RefusesAnotherPhonesGenesis_MissingSeals_AndAStateThatIsNotPaired()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        using var foreign = new SyntheticPhoneChain(userId);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);

        using var otherPhone = await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(foreign, foreign.Genesis(Start(host))));
        using var missing = await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host)), skipAGroup: true));
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.AccountState, AccountState.AwaitingPhone));
        }

        using var notPaired = await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))));

        Assert.Equal(HttpStatusCode.Conflict, otherPhone.StatusCode);
        Assert.Contains("NotThePhone", await otherPhone.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("Seals", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, notPaired.StatusCode);
        await using var after = host.Contexts.For(userId);
        Assert.Equal(0, await after.PhoneManifests.CountAsync());
        Assert.Equal(0, await after.PhoneKeySeals.CountAsync());
        Assert.True(host.Factory.Services.GetRequiredService<DeviceGrants>().IsSetupPhone(phone.DeviceId, userId));
    }

    [PostgresFact]
    public async Task SetupState_GoesFromAwaitingToPairedToReady_WithThePhonesModel()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        var awaiting = await StateAsync(browser);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        var paired = await StateAsync(browser);
        using var chain = new SyntheticPhoneChain(userId, phone.DeviceId);
        (await PhoneSetupFlows.CompleteAsync(phone, PhoneSetupFlows.CompleteBody(chain, chain.Genesis(Start(host))))).EnsureSuccessStatusCode();
        var ready = await StateAsync(browser);

        Assert.Equal("awaiting_phone", awaiting.GetProperty("state").GetString());
        Assert.True(awaiting.GetProperty("consented").GetBoolean());
        Assert.Equal("phone_paired", paired.GetProperty("state").GetString());
        Assert.Equal("SyntheticPhone1,1", paired.GetProperty("phoneModel").GetString());
        Assert.Equal("ready", ready.GetProperty("state").GetString());
    }

    [PostgresFact]
    public async Task ResetOfAPairedAccount_SendsItBackToAwaitingItsPhone_AndANewPhoneCanEnrol()
    {
        await using var host = IdentityHost.Start(PhoneSetupFlows.Enabled);
        var (userId, browser) = await PhoneSetupFlows.OwnerAsync(host);
        using var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ResetDueAt, host.Clock.GetUtcNow()));
        }

        await PhoneSetupResetTests.RunResetsAsync(host);

        Assert.Equal(AccountState.AwaitingPhone, (await PhoneSetupAccountTests.UserAsync(host, userId)).AccountState);

        // The phone the reset left behind goes with the next setup QR, and another one enrols.
        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        using var next = SyntheticPhone.Unenrolled(host);
        using var enrolled = await next.EnrolForSetupAsync(await PhoneSetupFlows.CodeAsync(signedIn));
        Assert.Equal(HttpStatusCode.OK, enrolled.StatusCode);
        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
    }

    private static async Task<JsonElement> StateAsync(Browser browser)
    {
        using var response = await browser.GetAsync("/account/setup");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
