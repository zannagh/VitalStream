// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Web.Tests;

public sealed class OriginCheckTests
{
    [Theory]
    [InlineData("POST", "/anything")]
    [InlineData("PUT", "/anything")]
    [InlineData("PATCH", "/anything")]
    [InlineData("DELETE", "/anything")]
    [InlineData("POST", "/_blazor/negotiate")]
    [InlineData("POST", "/alive")]
    public async Task StateChange_WithoutOrigin_IsForbidden(string method, string path)
    {
        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync(method, path, origin: null));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("https://evil.test")]
    [InlineData("https://sibling.vitalstream.test")]
    [InlineData("https://vitalstream.test.evil.test")]
    [InlineData("http://vitalstream.test")]
    [InlineData("https://vitalstream.test:8443")]
    [InlineData("https://vitalstream.test/")]
    public async Task StateChange_WithForeignOrigin_IsForbidden(string origin)
    {
        Assert.Equal(HttpStatusCode.Forbidden, await SendAsync("POST", "/_blazor/negotiate", origin));
    }

    [Theory]
    [InlineData("POST", "/_blazor/negotiate")]
    [InlineData("DELETE", "/anything")]
    public async Task StateChange_WithOwnOrigin_Passes(string method, string path)
    {
        // Nothing is mapped on these paths yet, so passing the check ends in 404.
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(method, path, TestHost.PublicOrigin));
    }

    [Theory]
    [InlineData("/_blazor", null, HttpStatusCode.Forbidden)]
    [InlineData("/_blazor", "https://evil.test", HttpStatusCode.Forbidden)]
    [InlineData("/another-hub", "https://evil.test", HttpStatusCode.Forbidden)]
    [InlineData("/_blazor", TestHost.PublicOrigin, HttpStatusCode.NotFound)]
    public async Task WebSocketUpgrade_NeedsOwnOrigin(string path, string? origin, HttpStatusCode expected)
    {
        Assert.Equal(expected, await SendAsync("GET", path, origin, upgrade: "WebSocket"));
    }

    [Theory]
    [InlineData("/_blazor", "https://evil.test", HttpStatusCode.Forbidden)]
    [InlineData("/_BLAZOR/negotiate", "https://evil.test", HttpStatusCode.Forbidden)]
    [InlineData("/_blazor", null, HttpStatusCode.NotFound)]
    [InlineData("/page", "https://evil.test", HttpStatusCode.NotFound)]
    public async Task SafeRequest_IsRefusedOnlyOnTheHubWithAForeignOrigin(
        string path,
        string? origin,
        HttpStatusCode expected)
    {
        // Browsers omit Origin on same-origin GET requests, which the hub's long-polling fallback uses.
        Assert.Equal(expected, await SendAsync("GET", path, origin));
    }

    [Fact]
    public async Task StateChange_IsForbidden_WhenNoPublicOriginIsConfigured()
    {
        var status = await SendAsync(
            "POST",
            "/anything",
            "http://localhost",
            environment: "Development",
            settings: ("VitalStream:Hosting:PublicOrigin", string.Empty));

        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    private static async Task<HttpStatusCode> SendAsync(
        string method,
        string path,
        string? origin,
        string? upgrade = null,
        string environment = "Production",
        params (string Key, string Value)[] settings)
    {
        await using var factory = TestHost.Create(environment, settings);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        if (origin is not null)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (upgrade is not null)
        {
            request.Headers.TryAddWithoutValidation("Upgrade", upgrade);
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }
}
