// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;
using VitalStream.Web.Logging;

namespace VitalStream.Web.Tests;

public sealed class AllowListLoggingTests
{
    [Theory]
    [InlineData(RequestLogMiddleware.Category, "StatusCode", 204, true)]
    [InlineData(RequestLogMiddleware.Category, "StatusCode", 72, false)]
    [InlineData(RequestLogMiddleware.Category, "StatusCode", "204", false)]
    [InlineData(RequestLogMiddleware.Category, "RequestMethod", "GET", true)]
    [InlineData(RequestLogMiddleware.Category, "RequestMethod", "synthetic", false)]
    [InlineData("VitalStream.Other", "StatusCode", 204, false)]
    [InlineData("Microsoft.Hosting.Lifetime", "address", "http://[::]:8080", true)]
    [InlineData("Microsoft.Hosting.Lifetime", "address", "http://host/path", false)]
    [InlineData("Microsoft.Hosting.Lifetime", "address", "http://host/?q=1", false)]
    [InlineData("Microsoft.Hosting.Lifetime", "address", "http://user@host", false)]
    [InlineData("VitalStream.Other", "HeartRate", 72, false)]
    [InlineData(VitalStream.Authentication.Uploads.UploadBudget.Category, "Budget", "DeviceDailyBytes", true)]
    [InlineData(VitalStream.Authentication.Uploads.UploadBudget.Category, "Budget", "HKQuantityTypeIdentifierHeartRate", false)]
    public void Field_IsAllowedOnlyForItsCategoryNameAndShape(string category, string name, object value, bool allowed)
    {
        Assert.Equal(allowed, AllowedLogFields.IsAllowed(category, name, value));
    }

    [Theory]
    [InlineData("VitalStream.Test", true)]
    [InlineData("Microsoft.Test", true)]
    [InlineData("ThirdParty.Test", false)]
    public void Template_IsWrittenForTrustedCategoriesOnly(string category, bool expected)
    {
        KeyValuePair<string, object?>[] state = [new("{OriginalFormat}", "constant template text")];

        var line = LogLineFormatter.Format(LogLevel.Information, category, new EventId(1), state, null);

        Assert.Equal(expected, line.Contains("constant template text", StringComparison.Ordinal));
    }

    [Fact]
    public void Line_IsOneLineOfJson()
    {
        var line = LogLineFormatter.Format(
            LogLevel.Error,
            "VitalStream.Test",
            new EventId(1),
            state: null,
            new InvalidOperationException("synthetic"));

        Assert.DoesNotContain('\n', line);
        using var json = System.Text.Json.JsonDocument.Parse(line);
        var exception = Assert.Single(json.RootElement.GetProperty("exceptions").EnumerateArray());
        Assert.Equal("System.InvalidOperationException", exception.GetProperty("type").GetString());
        Assert.DoesNotContain("synthetic", line, StringComparison.Ordinal);
    }
}
