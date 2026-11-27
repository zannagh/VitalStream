// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Telemetry;

/// <summary>OpenTelemetry traces and metrics with fixed limits. Logs are not exported.</summary>
public static class TelemetrySetup
{
    private const int MetricCardinalityLimit = 200;

    private const int ExportTimeoutMilliseconds = 10_000;

    public static void AddVitalStreamTelemetry(this WebApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(TelemetryOptions.SectionName).Get<TelemetryOptions>() ?? new();
        var endpoint = ParseEndpoint(options);

        // Written so that NaN is refused too.
        if (options.TraceSampleRatio is not (>= 0 and <= 1))
        {
            throw Refused("VitalStream:Telemetry:TraceSampleRatio must be between 0 and 1.");
        }

        // Read no trace headers or baggage: the instrumentation would otherwise adopt the caller's trace.
        Sdk.SetDefaultTextMapPropagator(new CompositeTextMapPropagator([]));

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService("vitalstream"))
            .WithTracing(tracing => ConfigureTracing(tracing, options.TraceSampleRatio, endpoint))
            .WithMetrics(metrics => ConfigureMetrics(metrics, endpoint));
    }

    private static Uri? ParseEndpoint(TelemetryOptions options)
    {
        if (string.IsNullOrEmpty(options.OtlpEndpoint))
        {
            return null;
        }

        if (!Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw Refused("VitalStream:Telemetry:OtlpEndpoint must be an http(s) URL.");
        }

        return uri.Scheme == Uri.UriSchemeHttps || options.OtlpEndpointIsInCluster
            ? uri
            : throw Refused(
                "VitalStream:Telemetry:OtlpEndpoint must use https, unless OtlpEndpointIsInCluster says that the " +
                "traffic stays inside the cluster.");
    }

    private static OptionsValidationException Refused(string message)
    {
        return new OptionsValidationException(Options.DefaultName, typeof(TelemetryOptions), [message]);
    }

    private static void ConfigureTracing(TracerProviderBuilder tracing, double sampleRatio, Uri? endpoint)
    {
        // Not parent-based: a caller must not be able to force sampling by sending its own trace header.
        tracing.SetSampler(new TraceIdRatioBasedSampler(sampleRatio));
        tracing.AddAspNetCoreInstrumentation(instrumentation =>
        {
            instrumentation.RecordException = false;
            instrumentation.Filter = context => !HealthEndpoints.IsHealthPath(context.Request.Path);
        });

        // Must stay before the exporter: processors run in the order they are added.
        tracing.AddProcessor(new SpanAllowListProcessor());
        if (endpoint is null)
        {
            return;
        }

        tracing.AddOtlpExporter(exporter =>
        {
            ConfigureExporter(exporter, endpoint);
            exporter.BatchExportProcessorOptions.MaxQueueSize = 2048;
            exporter.BatchExportProcessorOptions.MaxExportBatchSize = 512;
            exporter.BatchExportProcessorOptions.ExporterTimeoutMilliseconds = ExportTimeoutMilliseconds;
        });
    }

    private static void ConfigureMetrics(MeterProviderBuilder metrics, Uri? endpoint)
    {
        metrics.AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Server.Kestrel", "System.Runtime");
        metrics.AddView(_ => new MetricStreamConfiguration { CardinalityLimit = MetricCardinalityLimit });
        if (endpoint is not null)
        {
            metrics.AddOtlpExporter(exporter => ConfigureExporter(exporter, endpoint));
        }
    }

    private static void ConfigureExporter(OtlpExporterOptions exporter, Uri endpoint)
    {
        exporter.Endpoint = endpoint;
        exporter.Protocol = OtlpExportProtocol.Grpc;
        exporter.TimeoutMilliseconds = ExportTimeoutMilliseconds;
    }
}
