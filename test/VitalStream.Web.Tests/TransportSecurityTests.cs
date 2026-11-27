// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace VitalStream.Web.Tests;

public sealed class TransportSecurityTests
{
    [Theory]
    [InlineData("http://vitalstream.test/page", HttpStatusCode.Forbidden)]
    [InlineData("http://vitalstream.test/health", HttpStatusCode.OK)]
    [InlineData("http://vitalstream.test/alive", HttpStatusCode.OK)]
    [InlineData("https://vitalstream.test/page", HttpStatusCode.NotFound)]
    public async Task Production_ServesPlainHttpToHealthProbesOnly(string url, HttpStatusCode expected)
    {
        await using var factory = TestHost.Create("Production");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(url));

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("10.1.2.3", "10.0.0.0/8", HttpStatusCode.NotFound)]
    [InlineData("10.1.2.3", "10.1.2.3", HttpStatusCode.NotFound)]
    [InlineData("192.0.2.10", "10.0.0.0/8", HttpStatusCode.Forbidden)]
    [InlineData("127.0.0.1", "10.0.0.0/8", HttpStatusCode.Forbidden)]
    [InlineData("10.1.2.3", null, HttpStatusCode.Forbidden)]
    public async Task ForwardedProto_IsBelievedFromTrustedProxiesOnly(
        string peer,
        string? trusted,
        HttpStatusCode expected)
    {
        (string, string)[] settings = trusted is null ? [] : [("VitalStream:Hosting:TrustedProxies:0", trusted)];
        await using var factory = TestHost.Create("Production", settings)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(
                services => services.AddSingleton<IStartupFilter>(new RemoteAddressStartupFilter(peer))));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("http://vitalstream.test/page"));
        request.Headers.Add("X-Forwarded-Proto", "https");

        using var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }
}
