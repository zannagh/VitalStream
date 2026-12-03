// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Tests.Webhooks;

public sealed class WebhookUrlTests
{
    [Theory]
    [InlineData("https://hooks.example.test/in?x=1")]
    [InlineData("https://hooks.example.test:8443/in")]
    public void HttpsAddresses_AreAccepted(string text) => Assert.True(WebhookUrl.TryNormalize(text, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/relative")]
    [InlineData("http://hooks.example.test/")]
    [InlineData("ftp://hooks.example.test/")]
    [InlineData("file:///etc/hosts")]
    [InlineData("https://user:pass@hooks.example.test/")]
    [InlineData("https://hooks.example.test/#part")]
    [InlineData("https://hooks.example.test/\r\nX-Injected: 1")]
    public void EverythingElse_IsRefused(string? text) => Assert.False(WebhookUrl.TryNormalize(text, out _));

    [Fact]
    public void AnOverlongAddress_IsRefused() =>
        Assert.False(WebhookUrl.TryNormalize("https://hooks.example.test/" + new string('a', WebhookPolicy.MaxUrlLength), out _));
}
