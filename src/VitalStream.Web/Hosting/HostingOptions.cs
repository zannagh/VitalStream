// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Hosting;

/// <summary>Settings under <c>VitalStream:Hosting</c>.</summary>
public sealed class HostingOptions
{
    public const string SectionName = "VitalStream:Hosting";

    /// <summary>The URL users open, such as <c>https://health.example.org</c>. Required outside Development.</summary>
    public string? PublicOrigin { get; set; }

    /// <summary>
    /// Port on which <c>/health</c> and <c>/healthz</c> answer; on any other port they do not exist. The host must
    /// also listen on it, and it must not be published to the internet.
    /// </summary>
    public int HealthPort { get; set; } = 8081;

    /// <summary>Open connections on each listener other than the health port, WebSockets included.</summary>
    public long MaxConcurrentConnections { get; set; } = 256;

    /// <summary>Open upgraded connections, which are mostly WebSockets of open browser tabs.</summary>
    public long MaxConcurrentUpgradedConnections { get; set; } = 64;

    /// <summary>
    /// How many copies of the host run against the database. Only 1 is supported: rate limits and sign-in ceremonies are
    /// kept in the process, so more copies would multiply the limits. A deployment passes its replica count here, and the
    /// host refuses to start with any other value.
    /// </summary>
    public int Replicas { get; set; } = 1;

    /// <summary>
    /// IP addresses or CIDR ranges of reverse proxies that terminate TLS. Only their forwarded headers are believed.
    /// </summary>
    public IList<string> TrustedProxies { get; } = [];
}
