// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Api;
using VitalStream.Web.Limits;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// The API trusts only what the server can check: tampered rows are refused, data reads follow the keys the secret
/// opens, an address out of unknown-credential budget gets no lookups, and no endpoint runs without a caller.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ApiHardeningTests
{
    [PostgresFact]
    public async Task TamperedCredentialRow_GetsUnauthorized()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser);
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(HttpStatusCode.OK, (await consumer.MeAsync()).StatusCode);

        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Scopes, new[] { "read:vitals", "read:reproductive" }));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await consumer.MeAsync()).StatusCode);
    }

    [PostgresFact]
    public async Task ReadableGroups_FollowTheKeysTheSecretOpens_NotTheScopes()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["vitals", "sleep"]));
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(["sleep", "vitals"], await consumer.ReadableGroupsAsync());

        await using (var context = host.Contexts.For(userId))
        {
            await context.KeyWraps.Where(w => w.CredentialId == id && w.Group == TypeGroup.Sleep).ExecuteDeleteAsync();
        }

        Assert.Equal(["vitals"], await consumer.ReadableGroupsAsync());
    }

    [PostgresFact]
    public async Task BearerScheme_IsMatchedIgnoringCase()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (_, credential) = await CreatedAsync(browser);
        using var anonymous = new SyntheticConsumer(host, string.Empty);

        foreach (var scheme in new[] { "bearer", "BEARER", "BeArEr" })
        {
            using var response = await anonymous.SendAsync(
                HttpMethod.Get,
                "/api/v1/me",
                r => r.Headers.TryAddWithoutValidation("Authorization", scheme + " " + credential));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [PostgresFact]
    public async Task AddressOutOfUnknownBudget_IsRefusedBeforeAnyLookup()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var (_, credential) = await CreatedAsync(browser);
        using var prober = new SyntheticConsumer(host, "vs_malformed");
        for (var i = 0; i < IdentityLimiters.UnknownCredentialsPerWindow; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await prober.MeAsync()).StatusCode);
        }

        prober.Credential = ApiCredentialToken.Format(Guid.NewGuid(), RandomNumberGenerator.GetBytes(32));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await prober.MeAsync()).StatusCode);
        using var consumer = new SyntheticConsumer(host, credential);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await consumer.MeAsync()).StatusCode);
        host.Clock.Advance(IdentityLimiters.AccountWindow);
        Assert.Equal(HttpStatusCode.OK, (await consumer.MeAsync()).StatusCode);
    }

    [Fact]
    public async Task EndpointWithoutCaller_GetsUnauthorized_AndOneWithACallerRuns()
    {
        var filter = new ApiCallerFilter();
        var unset = Context(new ApiCaller());
        var result = await filter.InvokeAsync(unset, _ => ValueTask.FromResult<object?>("ran"));
        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);

        var caller = new ApiCaller();
        caller.Set(new ApiCredential { Name = "synthetic", Verifier = [], Scopes = [] }, new byte[32], []);
        Assert.Equal("ran", await filter.InvokeAsync(Context(caller), _ => ValueTask.FromResult<object?>("ran")));
    }

    private static DefaultEndpointFilterInvocationContext Context(ApiCaller caller)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(caller).BuildServiceProvider() };
        return new DefaultEndpointFilterInvocationContext(http);
    }
}
