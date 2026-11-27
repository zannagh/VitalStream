// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Web.Tests;

public sealed class RequestFilterTests
{
    [Theory]
    [InlineData("vitalstream.test", HttpStatusCode.NotFound)]
    [InlineData("VitalStream.TEST:8443", HttpStatusCode.NotFound)]
    [InlineData("evil.test", HttpStatusCode.BadRequest)]
    [InlineData("sibling.vitalstream.test", HttpStatusCode.BadRequest)]
    [InlineData("vitalstream.test.evil.test", HttpStatusCode.BadRequest)]
    [InlineData("10.1.2.3", HttpStatusCode.BadRequest)]
    public async Task Host_MustBeThatOfThePublicOrigin(string host, HttpStatusCode expected)
    {
        await using var factory = TestHost.Create();

        Assert.Equal(expected, await SendAsync(factory.CreateClient(), HttpMethod.Get, "/page", host));
    }

    [Fact]
    public async Task Host_IsNotCheckedForLiveness()
    {
        await using var factory = TestHost.Create();

        Assert.Equal(HttpStatusCode.OK, await SendAsync(factory.CreateClient(), HttpMethod.Get, "/alive", "10.1.2.3"));
    }

    [Fact]
    public async Task Host_IsNotCheckedWhenDevelopmentHasNoPublicOrigin()
    {
        await using var factory = TestHost.Create("Development", ("VitalStream:Hosting:PublicOrigin", string.Empty));

        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(factory.CreateClient(), HttpMethod.Get, "/page", "x.test"));
    }

    [Theory]
    [InlineData("/page")]
    [InlineData("/alive")]
    [InlineData("/_blazor")]
    public async Task Trace_IsNotAllowed(string path)
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Trace, new Uri(path, UriKind.Relative));
        request.Headers.Add("Origin", TestHost.PublicOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.DoesNotContain("TRACE", response.Content.Headers.Allow);
        Assert.Contains("GET", response.Content.Headers.Allow);
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, HttpMethod method, string path, string host)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Host = host;
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
