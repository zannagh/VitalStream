// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.Devices;

namespace VitalStream.Web.Tests.Devices;

public sealed class DeviceCredentialTests
{
    [Fact]
    public void Credential_RoundTripsToItsDeviceAndSecretHash()
    {
        var id = Guid.NewGuid();
        var secret = RandomNumberGenerator.GetBytes(DeviceCredential.SecretBytes);

        var text = DeviceCredential.Format(id, secret);

        Assert.StartsWith("vsd_" + id.ToString("N") + "_", text, StringComparison.Ordinal);
        Assert.True(DeviceCredential.TryParse(text, out var parsedId, out var hash));
        Assert.Equal(id, parsedId);
        Assert.Equal(SHA256.HashData(secret), hash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("vs_0123456789abcdef0123456789abcdef_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("vsd_0123456789ABCDEF0123456789abcdef_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("vsd_0123456789abcdef0123456789abcdef-AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("vsd_0123456789abcdef0123456789abcdef_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("vsd_0123456789abcdef0123456789abcdef_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("vsd_0123456789abcdef0123456789abcde_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Malformed_IsRefused(string? text)
    {
        Assert.False(DeviceCredential.TryParse(text, out _, out var hash));
        Assert.Null(hash);
    }
}
