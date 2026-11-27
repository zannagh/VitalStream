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
    /// IP addresses or CIDR ranges of reverse proxies that terminate TLS. Only their forwarded headers are believed.
    /// </summary>
    public IList<string> TrustedProxies { get; } = [];
}
