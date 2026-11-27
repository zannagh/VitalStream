// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using Microsoft.Extensions.Options;
using VitalStream.Web.Telemetry;

namespace VitalStream.Web.Tests;

public sealed class TelemetryTests
{
    [Fact]
    public void Processor_KeepsOnlyAllowListedTagsAndDropsFreeText()
    {
        using var activity = new Activity("test");
        activity.Start();
        activity.SetTag("url.query", "synthetic");
        activity.SetTag("url.path", "synthetic");
        activity.SetTag("db.statement", "synthetic");
        activity.SetTag("db.query.text", "synthetic");
        activity.SetTag("user_agent.original", "synthetic");
        activity.SetTag("client.address", "synthetic");
        activity.SetTag("server.address", "synthetic");
        activity.SetTag("http.route", new string('r', 1000));
        activity.SetTag("http.response.status_code", 200);
        activity.TraceStateString = "vendor=synthetic";
        activity.SetStatus(ActivityStatusCode.Error, "synthetic");
        using var processor = new SpanAllowListProcessor();

        processor.OnEnd(activity);

        Assert.Equal(
            ["http.response.status_code", "http.route"],
            activity.TagObjects.Select(tag => tag.Key).Order(StringComparer.Ordinal));
        Assert.Equal(SpanAllowListProcessor.MaxValueLength, ((string)activity.GetTagItem("http.route")!).Length);
        Assert.Null(activity.TraceStateString);
        Assert.Null(activity.StatusDescription);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Processor_WithholdsSpansWithEventsOrLinks(bool addEvent, bool addLink, bool exported)
    {
        ActivityLink[] links = addLink ? [new ActivityLink(default)] : [];
        using var source = new ActivitySource("VitalStream.Tests.Withheld");
        using var listener = new ActivityListener
        {
            ShouldListenTo = candidate => candidate == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity(ActivityKind.Server, default(ActivityContext), links: links)!;
        if (addEvent)
        {
            activity.AddEvent(new ActivityEvent("synthetic"));
        }

        using var processor = new SpanAllowListProcessor();

        processor.OnEnd(activity);

        // Exporters skip a span that is not marked as recorded.
        Assert.Equal(exported, activity.Recorded);
    }

    [Theory]
    [InlineData("https://collector.test:4317", false, true)]
    [InlineData("http://collector.monitoring:4317", false, false)]
    [InlineData("http://collector.monitoring:4317", true, true)]
    public async Task PlaintextCollector_NeedsTheInClusterMark(string endpoint, bool inCluster, bool starts)
    {
        await using var factory = TestHost.Create(
            settings:
            [
                ("VitalStream:Telemetry:OtlpEndpoint", endpoint),
                ("VitalStream:Telemetry:OtlpEndpointIsInCluster", inCluster ? "true" : "false"),
            ]);

        var failure = Record.Exception(() => factory.CreateClient());

        Assert.Equal(starts, failure is null);
    }

    [Theory]
    [InlineData("-0.1")]
    [InlineData("1.1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public async Task SampleRatioOutsideZeroToOne_StopsTheHostAsARefusedSetting(string ratio)
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:Telemetry:TraceSampleRatio", ratio));

        var failure = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("TraceSampleRatio", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.25")]
    [InlineData("1")]
    public async Task SampleRatioFromZeroToOne_IsAccepted(string ratio)
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:Telemetry:TraceSampleRatio", ratio));

        Assert.Null(Record.Exception(() => factory.CreateClient()));
    }

    [Theory]
    [InlineData("collector:4317")]
    [InlineData("file:///tmp/collector")]
    public async Task InvalidCollectorAddress_StopsTheHost(string endpoint)
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:Telemetry:OtlpEndpoint", endpoint));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }
}
