// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Telemetry;

/// <summary>Settings under <c>VitalStream:Telemetry</c>.</summary>
public sealed class TelemetryOptions
{
    public const string SectionName = "VitalStream:Telemetry";

    /// <summary>
    /// OTLP/gRPC collector for traces and metrics. Nothing is exported while this is empty. Point it only at a
    /// collector you run: request counts and timings show when health data is synced.
    /// </summary>
    public string? OtlpEndpoint { get; set; }

    /// <summary>
    /// Allows a plain http collector address. Set it only when the collector is reached inside the cluster or on
    /// the same host. The host cannot check this.
    /// </summary>
    public bool OtlpEndpointIsInCluster { get; set; }

    /// <summary>Share of requests that are traced, from 0 to 1.</summary>
    public double TraceSampleRatio { get; set; } = 1;
}
