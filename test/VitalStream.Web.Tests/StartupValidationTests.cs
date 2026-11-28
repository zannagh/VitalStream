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
    [InlineData("VitalStream:Hosting:HealthPort", "0")]
    [InlineData("VitalStream:Hosting:HealthPort", "70000")]
    [InlineData("VitalStream:Hosting:MaxConcurrentConnections", "0")]
    [InlineData("VitalStream:Hosting:MaxConcurrentUpgradedConnections", "-1")]
    [InlineData("VitalStream:Hosting:Replicas", "2")]
    [InlineData("VitalStream:Hosting:Replicas", "0")]
    public async Task Production_RefusesUnsafeSettings(string key, string value)
    {
        await using var factory = TestHost.Create("Production", (key, value));

        Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Development_RefusesAnHttpsPublicOrigin()
    {
        await using var factory = TestHost.Create(
            "Development",
            ("VitalStream:Hosting:PublicOrigin", TestHost.PublicOrigin));

        var failure = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("Development", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("203.0.113.7")]
    [InlineData("203.0.113.7/32")]
    [InlineData("::1")]
    [InlineData("10.1.0.0/16")]
    [InlineData("172.17.0.0/16")]
    [InlineData("192.168.215.0/24")]
    [InlineData("100.64.0.0/16")]
    [InlineData("127.0.0.0/16")]
    [InlineData("fd00:1:2::/48")]
    public void TrustedProxy_MayBeAnAddressOrASmallPrivateRange(string entry)
    {
        Assert.True(TrustedProxySetup.IsValidEntry(entry));
    }

    [Theory]
    [InlineData("10.0.0.0/8")]
    [InlineData("10.0.0.0/15")]
    [InlineData("172.16.0.0/12")]
    [InlineData("fd00::/47")]
    [InlineData("203.0.113.0/24")]
    [InlineData("172.32.0.0/16")]
    [InlineData("2001:db8:1::/48")]
    [InlineData("::/48")]
    [InlineData("::ffff:0:0/96")]
    [InlineData("::ffff:0.0.0.0/96")]
    [InlineData("::ffff:10.1.0.0/112")]
    [InlineData("::ffff:10.1.2.3")]
    [InlineData("0.0.0.0/0")]
    [InlineData("::")]
    [InlineData("proxy.internal")]
    public void TrustedProxy_MayNotBeBroadPublicOrIPv4Mapped(string entry)
    {
        Assert.False(TrustedProxySetup.IsValidEntry(entry));
    }

    [Fact]
    public async Task Production_RefusesToListenWithoutTlsOrTrustedProxy()
    {
        await using var factory = TestHost.Create("Production", TestHost.AnyPort);
        factory.UseKestrel();

        var failure = Assert.Throws<OptionsValidationException>(factory.StartServer);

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
