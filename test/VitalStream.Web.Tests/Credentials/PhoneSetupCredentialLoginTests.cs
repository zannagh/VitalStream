// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Webhooks.ManagementFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// Credentials of an account made by phone setup sign in: the account row, its credentials and the anchor all carry key
/// epoch 0 (the phone chain's own key epoch is another number), also after a reset back to setup and a new genesis.
/// </summary>
public sealed class PhoneSetupCredentialLoginTests
{
    [PostgresFact]
    public async Task AnApprovedReaderAndAManagementKey_SignIn()
    {
        await using var host = IdentityHost.Start();
        var account = await MovedWithClientsAsync(host);

        await AssertSignInAsync(host, account);
    }

    [PostgresFact]
    public async Task AfterAResetBackToSetupAndANewGenesis_AnApprovedReaderAndAManagementKey_SignIn()
    {
        await using var host = IdentityHost.Start();
        var first = await MovedWithClientsAsync(host);
        await PhoneSetupReadyResetTests.ResetAsync(host, first.UserId);
        Assert.Equal(0, await AccountEpochAsync(host, first.UserId));

        // A new phone sends a new genesis; the browser signed in afresh makes the clients.
        var browser = await IdentityFlows.SignedInAsync(host, first.UserId);
        var phone = await PhoneSetupFlows.EnrolledAsync(host, browser);
        var genesis = PhoneKeyFlows.SignedGenesis(first.UserId, phone.DeviceId, host.Clock.GetUtcNow().ToUnixTimeMilliseconds() - 1000);
        using (var done = await PhoneSetupFlows.CompleteAsync(phone, genesis.Body))
        {
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        }

        await AssertSignInAsync(host, first with { Browser = browser, Phone = phone, Change2 = genesis });
    }

    private static async Task AssertSignInAsync(IdentityHost host, MovedWithClients account)
    {
        Assert.Equal(1, account.Change2.Manifest.KeyEpoch);
        Assert.Equal(0, await AccountEpochAsync(host, account.UserId));
        Assert.Equal(0, host.Factory.Services.GetRequiredService<ManifestAnchors>().AnchoredKeyEpoch(account.UserId));

        var (readerId, token) = await CredentialFlows.CreatedAsync(account.Browser, CredentialFlows.Body(read: ["vitals"]));
        var grant = Grant(account, readerId, host.Clock.GetUtcNow());
        await ListAsync(host, account, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(account, Upload(account, readerId, grant))).StatusCode);
        Assert.Equal(0, (await CredentialFlows.RowAsync(host, account.UserId, readerId)).KeyEpoch);
        using (var reader = new SyntheticConsumer(host, token))
        {
            Assert.Equal(["vitals"], await reader.ReadableGroupsAsync());
            using var types = await reader.SendAsync(HttpMethod.Get, "/api/v1/types");
            Assert.Equal(HttpStatusCode.OK, types.StatusCode);
        }

        var (keyId, key) = await KeyAsync(account.Browser, ["vitals"]);
        Assert.Equal(0, (await CredentialFlows.RowAsync(host, account.UserId, keyId)).KeyEpoch);
        using var agent = new SyntheticConsumer(host, key);
        var (status, keys) = await SendAsync(agent, HttpMethod.Get, ApiPath + "/keys");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(keys.GetProperty("awaitsPhone").GetBoolean());
    }

    private static async Task<int> AccountEpochAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.Select(u => u.KeyEpoch).SingleAsync();
    }
}
