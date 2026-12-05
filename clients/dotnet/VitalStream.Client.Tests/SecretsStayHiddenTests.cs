// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;
using VitalStream.Client.Webhooks;

namespace VitalStream.Client.Tests;

/// <summary>No key or secret shows in ToString or in an exception. Every value here is made up.</summary>
public sealed class SecretsStayHiddenTests
{
    private const string SecretPart = "Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8ZcanarA";
    private const string Secret = "vsw_0123456789abcdef0123456789abcdef_" + SecretPart;

    [Fact]
    public void AWebhookSecret_ShowsOnlyItsId()
    {
        var text = WebhookSecret.Parse(Secret).ToString();

        Assert.DoesNotContain(SecretPart, text, StringComparison.Ordinal);
        Assert.Contains("0123456789abcdef0123456789abcdef", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Secret + "x")]
    [InlineData("vsw_0123456789abcdef0123456789abcdef_Zcanaryq8Zcanaryq8Zcanaryq8Zcanaryq8Zcanary")]
    [InlineData("vs_0123456789abcdef0123456789abcdef_" + SecretPart)]
    [InlineData("vsw_0123456789ABCDEF0123456789abcdef_" + SecretPart)]
    public void AMalformedSecret_IsNotRepeatedInTheError(string text)
    {
        var error = Assert.Throws<FormatException>(() => WebhookSecret.Parse(text));

        Assert.DoesNotContain("Zcanaryq8", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AReceiverKey_ShowsOnlyItsPublicKey()
    {
        var key = ReceiverKey.Generate();

        Assert.DoesNotContain(key.ExportPrivateKey(), key.ToString(), StringComparison.Ordinal);
        Assert.Contains(key.PublicKey, key.ToString(), StringComparison.Ordinal);
        Assert.Equal(key.PublicKey, ReceiverKey.Parse(key.ExportPrivateKey()).PublicKey);
    }

    [Theory]
    [InlineData("not base64 Zcanaryq8")]
    [InlineData("Zcanaryq8Zcanary")]
    public void AMalformedPrivateKey_IsNotRepeatedInTheError(string text)
    {
        var error = Assert.Throws<FormatException>(() => ReceiverKey.Parse(text));

        Assert.DoesNotContain("Zcanaryq8", error.ToString(), StringComparison.Ordinal);
    }
}
