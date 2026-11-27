// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Tests;

public sealed class CrashReportTests
{
    private const string Marker = "vscanary7q9xz";

    [Fact]
    public void Report_HasTypesAndStackButNoMessages()
    {
        var failure = Catch(() => throw new InvalidOperationException(Marker, new FormatException(Marker)));
        failure.Data["value"] = Marker;

        var report = CrashReport.Format(failure);

        Assert.Contains("System.InvalidOperationException", report, StringComparison.Ordinal);
        Assert.Contains("System.FormatException", report, StringComparison.Ordinal);
        Assert.Contains(nameof(CrashReportTests), report, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, report, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_KeepsOurOwnValidationMessages()
    {
        var first = new OptionsValidationException("a", typeof(HostingOptions), ["First setting is wrong."]);
        var second = new OptionsValidationException("b", typeof(HostingOptions), ["Second setting is wrong."]);

        var report = CrashReport.Format(new AggregateException(first, second));

        Assert.Contains("First setting is wrong.", report, StringComparison.Ordinal);
        Assert.Contains("Second setting is wrong.", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Report_OfSomethingThatIsNotAnException_NamesOnlyItsType()
    {
        var report = CrashReport.Format(Marker);

        Assert.DoesNotContain(Marker, report, StringComparison.Ordinal);
        Assert.Contains("System.String", report, StringComparison.Ordinal);
    }

    private static Exception Catch(Action action)
    {
        return Record.Exception(action)!;
    }
}
