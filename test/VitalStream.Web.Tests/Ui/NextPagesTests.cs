// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Web.Ui;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The unlock page goes only to fixed addresses that start at the root.</summary>
public sealed class NextPagesTests
{
    [Theory]
    [InlineData("data", "/data")]
    [InlineData("devices", "/devices")]
    [InlineData("security", "/security")]
    [InlineData("security-keys", "/security/keys")]
    [InlineData("/devices", "/fallback")]
    [InlineData("https://evil.test", "/fallback")]
    [InlineData("//evil.test", "/fallback")]
    [InlineData(null, "/fallback")]
    public void AKeyNamesAPage_AndAnAddressNamesNothing(string? key, string expected) =>
        Assert.Equal(expected, NextPages.After(key, "/fallback"));
}
