// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace VitalStream.Web.Tests;

public sealed class HealthEndpointTests
{
    [Theory]
    [InlineData("/alive", 8080)]
    [InlineData("/alive/", 8080)]
    [InlineData("/alive", 8081)]
    [InlineData("/health", 8081)]
    [InlineData("/health/", 8081)]
    [InlineData("/healthz", 8081)]
    public async Task HealthEndpoint_ReturnsOnlyTheStatusWordEvenOverPlainHttpByAddress(string path, int port)
    {
        var (status, body) = await GetAsync(path, port);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Healthy", body);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/")]
    [InlineData("/HEALTH")]
    [InlineData("/healthz")]
    [InlineData("/healthz/")]
    public async Task ReadinessEndpoint_DoesNotExistOnThePublicPort(string path)
    {
        var (status, body) = await GetAsync(path, 8080);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Empty(body);
    }

    [Fact]
    public async Task ReadinessEndpoint_FollowsTheConfiguredPort()
    {
        var (status, _) = await GetAsync("/health", 9100, ("VitalStream:Hosting:HealthPort", "9100"));

        Assert.Equal(HttpStatusCode.OK, status);
    }

    // The address is not the public host name and the scheme is plain HTTP, as with a probe inside a cluster.
    private static async Task<(HttpStatusCode Status, string Body)> GetAsync(
        string path,
        int port,
        params (string Key, string Value)[] settings)
    {
        await using var factory = TestHost.Create(settings: settings)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(
                services => services.AddSingleton<IStartupFilter>(new ConnectionStartupFilter(localPort: port))));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"http://10.1.2.3{path}"));

        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
