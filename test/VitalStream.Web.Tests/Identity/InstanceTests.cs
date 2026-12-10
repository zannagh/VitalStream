// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Core.Tests;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Tests.Identity;

[Trait("Db", "Postgres")]
public sealed class InstanceTests
{
    [PostgresFact]
    public async Task FreshInstance_IsInviteOnlyAndClaimable_ToAnAnonymousCaller()
    {
        await using var host = IdentityHost.Start();
        using var browser = host.NewBrowser();

        using var response = await browser.GetAsync("/auth/instance");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("max-age=300", response.Headers.CacheControl?.ToString());
        Assert.Equal(
            ["v", "signUp", "claimable", "source", "minApp"],
            body.EnumerateObject().Select(p => p.Name));
        Assert.Equal(1, body.GetProperty("v").GetInt32());
        Assert.Equal("invite", body.GetProperty("signUp").GetString());
        Assert.True(body.GetProperty("claimable").GetBoolean());
        Assert.Equal("https://github.com/zannagh/VitalStream", body.GetProperty("source").GetString());
        Assert.Equal(InstanceEndpoints.MinimumAppVersion, body.GetProperty("minApp").GetString());
    }

    [PostgresFact]
    public async Task PublicSignUp_IsReportedAsOpen()
    {
        await using var host = IdentityHost.Start(("VitalStream:SignUp:PublicEnabled", "true"));

        var body = await GetAsync(host);

        Assert.Equal("open", body.GetProperty("signUp").GetString());
        Assert.True(body.GetProperty("claimable").GetBoolean());
    }

    [PostgresFact]
    public async Task ClaimedInstance_IsNoLongerClaimable()
    {
        await using var host = IdentityHost.Start();
        using var owner = await InviteTests.OwnerAsync(host);

        var body = await GetAsync(host);

        Assert.False(body.GetProperty("claimable").GetBoolean());
        Assert.Equal("invite", body.GetProperty("signUp").GetString());
    }

    [PostgresFact]
    public async Task AccountThatIsNotTheOwner_LeavesTheInstanceClaimable()
    {
        await using var host = IdentityHost.Start(("VitalStream:SignUp:PublicEnabled", "true"));
        using var key = new SoftwareAuthenticator();
        using var signedUp = await InviteTests.SignUpAsync(host.NewBrowser(), key, code: null);
        signedUp.EnsureSuccessStatusCode();

        var body = await GetAsync(host);

        Assert.True(body.GetProperty("claimable").GetBoolean());
    }

    private static async Task<JsonElement> GetAsync(IdentityHost host)
    {
        using var browser = host.NewBrowser();
        using var response = await browser.GetAsync("/auth/instance");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
