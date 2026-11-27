// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Tests;

public sealed class StartupValidationTests
{
    [Theory]
    [InlineData("VitalStream:Hosting:PublicOrigin", "")]
    [InlineData("VitalStream:Hosting:PublicOrigin", "http://vitalstream.test")]
    [InlineData("VitalStream:Hosting:PublicOrigin", "https://vitalstream.test/app")]
    [InlineData("VitalStream:Hosting:TrustedProxies:0", "proxy.internal")]
    [InlineData("VitalStream:Hosting:TrustedProxies:0", "0.0.0.0/0")]
    [InlineData("VitalStream:Hosting:TrustedProxies:0", "::/0")]
    [InlineData("VitalStream:Hosting:TrustedProxies:0", "0.0.0.0")]
    [InlineData("ForwardedHeaders_Enabled", "true")]
    public async Task Production_RefusesUnsafeSettings(string key, string value)
    {
        await using var factory = TestHost.Create("Production", (key, value));

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Production_RefusesToListenWithoutTlsOrTrustedProxy()
    {
        await using var factory = TestHost.Create("Production", TestHost.AnyPort);
        factory.UseKestrel();

        var failure = Assert.Throws<InvalidOperationException>(factory.StartServer);

        Assert.Contains("without TLS", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true, "https://[::]:8443")]
    [InlineData(false, false, "https://[::]:8443", "http://[::]:8080")]
    [InlineData(true, true, "http://[::]:8080")]
    public void Transport_NeedsTlsEverywhereOrATrustedProxy(
        bool hasTrustedProxy,
        bool expected,
        params string[] addresses)
    {
        Assert.Equal(expected, TransportGuard.IsAcceptable(addresses, hasTrustedProxy));
    }

    [Theory]
    [InlineData("https://Health.Example.org/", "https://health.example.org")]
    [InlineData("https://health.example.org:443", "https://health.example.org")]
    [InlineData("https://health.example.org:8443", "https://health.example.org:8443")]
    [InlineData("https://bücher.example", "https://xn--bcher-kva.example")]
    [InlineData("https://[2001:db8::1]:8443", "https://[2001:db8::1]:8443")]
    public void PublicOrigin_IsNormalizedToWhatBrowsersSend(string configured, string expected)
    {
        Assert.True(WebOrigin.TryNormalize(configured, out var origin));
        Assert.Equal(expected, origin);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("health.example.org")]
    [InlineData("ftp://health.example.org")]
    [InlineData("https://user@health.example.org")]
    [InlineData("https://health.example.org/?q=1")]
    public void PublicOrigin_RejectsAnythingButABareWebOrigin(string? configured)
    {
        Assert.False(WebOrigin.TryNormalize(configured, out _));
    }
}
