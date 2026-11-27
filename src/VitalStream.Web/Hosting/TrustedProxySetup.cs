// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace VitalStream.Web.Hosting;

/// <summary>Parses the trusted proxy list and limits forwarded headers to it.</summary>
public static class TrustedProxySetup
{
    private const int MinIPv4PrefixLength = 16;

    private const int MinIPv6PrefixLength = 48;

    private static readonly IPNetwork[] PrivateNetworks =
    [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10"),
    ];

    /// <summary>
    /// Anything a trusted entry covers can claim that its request arrived over TLS. So an entry is one address, or
    /// a small range inside private space. IPv4-mapped forms are refused: <c>::ffff:0:0/96</c> covers all of IPv4.
    /// </summary>
    public static bool IsValidEntry(string entry)
    {
        return entry.Contains('/', StringComparison.Ordinal)
            ? IPNetwork.TryParse(entry, out var network) && IsValidNetwork(network)
            : IPAddress.TryParse(entry, out var address) && IsValidAddress(address);
    }

    /// <summary>X-Forwarded-Host is deliberately not read: the public origin comes from configuration.</summary>
    public static void Apply(ForwardedHeadersOptions options, IEnumerable<string> entries)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

        // Replace the loopback defaults: only what the operator listed is trusted.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (var entry in entries)
        {
            if (entry.Contains('/', StringComparison.Ordinal))
            {
                options.KnownIPNetworks.Add(IPNetwork.Parse(entry));
            }
            else
            {
                options.KnownProxies.Add(IPAddress.Parse(entry));
            }
        }
    }

    private static bool IsValidAddress(IPAddress address)
    {
        return !address.IsIPv4MappedToIPv6 && !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any);
    }

    private static bool IsValidNetwork(IPNetwork network)
    {
        var isIPv4 = network.BaseAddress.AddressFamily == AddressFamily.InterNetwork;
        if (!IsValidAddress(network.BaseAddress))
        {
            return false;
        }

        // A full-length range is a single address, which may be public.
        return network.PrefixLength == (isIPv4 ? 32 : 128) ||
               (network.PrefixLength >= (isIPv4 ? MinIPv4PrefixLength : MinIPv6PrefixLength) &&
                PrivateNetworks.Any(range =>
                    network.PrefixLength >= range.PrefixLength && range.Contains(network.BaseAddress)));
    }
}
