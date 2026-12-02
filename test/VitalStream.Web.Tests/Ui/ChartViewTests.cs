// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VitalStream.Authentication.Browsing;
using VitalStream.Web.Ui.Browsing;
using VitalStream.Web.Ui.Shared;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The chart's markup, which must not depend on the server's culture.</summary>
public sealed class ChartViewTests
{
    [Fact]
    public async Task PointPositions_UseADecimalPoint_InACommaCulture()
    {
        var chart = SampleChart.For([Sample(0, 1), Sample(7, 3), Sample(10, 2)])!;
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
            await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);

            var html = await renderer.Dispatcher.InvokeAsync(async () =>
                (await renderer.RenderComponentAsync<ChartView>(ParameterView.FromDictionary(new Dictionary<string, object?> { ["Chart"] = chart }))).ToHtmlString());

            Assert.Contains("cx=\"417.6\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("417,6", html, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static DecryptedSample Sample(long at, double value) =>
        new(at, at, "{\"value\":" + value.ToString("R", CultureInfo.InvariantCulture) + "}", false);
}
