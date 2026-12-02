// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;

namespace VitalStream.Authentication.Webhooks;

/// <summary>The operator's webhook settings.</summary>
public sealed class WebhookOptions
{
    public const string SectionName = "VitalStream:Webhooks";

    private static readonly int[] DefaultPorts = [443, 8443];

    /// <summary>Gets or sets a value indicating whether the server delivers webhooks; off, they wait where they are.</summary>
    public bool Deliver { get; set; } = true;

    /// <summary>Gets or sets the ports a target may use; 443 and 8443 when empty.</summary>
    public int[]? AllowedPorts { get; set; }

    /// <summary>Gets or sets further networks (CIDR) no webhook may reach, such as the server's own public range.</summary>
    public string[]? BlockedNetworks { get; set; }

    public bool AllowsPort(int port) => (AllowedPorts is { Length: > 0 } ports ? ports : DefaultPorts).Contains(port);

    public bool IsValid() =>
        (AllowedPorts ?? []).All(p => p is > 0 and <= 65535) && (BlockedNetworks ?? []).All(n => IPNetwork.TryParse(n, out _));

    /// <summary>Whether a webhook may reach <paramref name="address"/>: a public one outside the operator's networks.</summary>
    public bool AllowsAddress(IPAddress address) =>
        PublicAddresses.IsPublic(address) && !(BlockedNetworks ?? []).Any(n => IPNetwork.Parse(n).Contains(address));
}
