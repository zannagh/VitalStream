// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests;

public sealed class CrashProcessTests
{
    private const string Marker = "vscanary7q9xz";

    [Fact]
    public async Task UnreadableSetting_ExitsWithoutPrintingItsValue()
    {
        // The configuration binder puts the value into its exception message.
        var (exitCode, output) = await HostProcess.RunToExitAsync(
            ("VitalStream__Hosting__PublicOrigin", TestHost.PublicOrigin),
            ("VitalStream__SignUp__PublicEnabled", Marker));

        Assert.Equal(1, exitCode);
        Assert.Contains("System.InvalidOperationException", output, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("", "VitalStream:Hosting:PublicOrigin")]
    [InlineData(TestHost.PublicOrigin, "without TLS")]
    public async Task RefusedStart_SaysWhy(string publicOrigin, string expected)
    {
        var (exitCode, output) = await HostProcess.RunToExitAsync(
            ("VitalStream__Hosting__PublicOrigin", publicOrigin));

        Assert.Equal(1, exitCode);
        Assert.Contains(expected, output, StringComparison.Ordinal);
    }
}
