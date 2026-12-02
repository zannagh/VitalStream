// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Tests.Webhooks;

public sealed class WebhookOptionsTests
{
    [Fact]
    public void ByDefault_TwoPortsAndPublicAddresses_AreAllowed()
    {
        var options = new WebhookOptions();

        Assert.Equal([true, true, false, false], new[] { 443, 8443, 22, 80 }.Select(options.AllowsPort));
        Assert.True(options.AllowsAddress(IPAddress.Parse("1.1.1.1")));
        Assert.True(options.IsValid());
    }

    [Fact]
    public void TheOperatorsNetworks_AreRefused_OnTopOfTheOthers()
    {
        var options = new WebhookOptions { BlockedNetworks = ["1.1.1.0/24", "2606:4700::/32"] };

        Assert.False(options.AllowsAddress(IPAddress.Parse("1.1.1.1")));
        Assert.False(options.AllowsAddress(IPAddress.Parse("2606:4700::1111")));
        Assert.False(options.AllowsAddress(IPAddress.Loopback));
        Assert.True(options.AllowsAddress(IPAddress.Parse("9.9.9.9")));
    }

    [Fact]
    public void SettingsThatCannotBeRead_AreInvalid()
    {
        Assert.False(new WebhookOptions { BlockedNetworks = ["not a network"] }.IsValid());
        Assert.False(new WebhookOptions { AllowedPorts = [0] }.IsValid());
        Assert.False(new WebhookOptions { AllowedPorts = [70000] }.IsValid());
    }
}
