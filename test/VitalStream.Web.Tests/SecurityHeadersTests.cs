// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Web.Tests;

public sealed class SecurityHeadersTests
{
    private const string ExpectedPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
        "connect-src 'self'; manifest-src 'self'; worker-src 'self'; form-action 'self'; base-uri 'none'; object-src 'none'; " +
        "frame-ancestors 'none'; require-trusted-types-for 'script'; trusted-types vs-reader";

    private const string ExpectedPermissions =
        "accelerometer=(), autoplay=(), browsing-topics=(), camera=(), display-capture=(), encrypted-media=(), " +
        "fullscreen=(), geolocation=(), gyroscope=(), hid=(), idle-detection=(), local-fonts=(), magnetometer=(), " +
        "microphone=(), midi=(), payment=(), picture-in-picture=(), publickey-credentials-create=(self), " +
        "publickey-credentials-get=(self), screen-wake-lock=(), serial=(), usb=(), web-share=(), xr-spatial-tracking=()";

    [Theory]
    [InlineData("/alive", HttpStatusCode.OK)]
    [InlineData("/does-not-exist", HttpStatusCode.NotFound)]
    public async Task Response_CarriesSecurityHeaders(string path, HttpStatusCode expected)
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.Equal(expected, response.StatusCode);
        AssertHeader(response, "Content-Security-Policy", ExpectedPolicy);
        AssertHeader(response, "X-Content-Type-Options", "nosniff");
        AssertHeader(response, "X-Frame-Options", "DENY");
        AssertHeader(response, "Referrer-Policy", "same-origin");
        AssertHeader(response, "Cross-Origin-Opener-Policy", "same-origin");
        AssertHeader(response, "Cross-Origin-Resource-Policy", "same-origin");
        AssertHeader(response, "Permissions-Policy", ExpectedPermissions);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task ContentSecurityPolicy_AllowsNothingUnsafeAndNoForeignSource()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/alive", UriKind.Relative));
        var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));

        Assert.DoesNotContain("unsafe", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("*", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("http", policy, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://vitalstream.test", "max-age=31536000; includeSubDomains")]
    [InlineData("http://vitalstream.test", null)]
    public async Task StrictTransportSecurity_IsSentOnHttpsOnly(string baseAddress, string? expected)
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();
        client.BaseAddress = new Uri(baseAddress);

        using var response = await client.GetAsync(new Uri("/alive", UriKind.Relative));

        var sent = response.Headers.TryGetValues("Strict-Transport-Security", out var values);
        Assert.Equal(expected, sent ? Assert.Single(values!) : null);
    }

    private static void AssertHeader(HttpResponseMessage response, string name, string expected)
    {
        var found = response.Headers.TryGetValues(name, out var values) ||
                    response.Content.Headers.TryGetValues(name, out values);

        Assert.True(found, $"Missing header {name}");
        Assert.Equal(expected, Assert.Single(values!));
    }
}
