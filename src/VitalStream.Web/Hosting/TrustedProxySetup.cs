// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = System.Net.IPNetwork;

namespace VitalStream.Web.Hosting;

/// <summary>Parses the trusted proxy list and limits forwarded headers to it.</summary>
public static class TrustedProxySetup
{
    /// <summary>A range of length zero would trust every sender, so it does not count as a valid entry.</summary>
    public static bool IsValidEntry(string entry)
    {
        return entry.Contains('/', StringComparison.Ordinal)
            ? IPNetwork.TryParse(entry, out var network) && network.PrefixLength > 0
            : IPAddress.TryParse(entry, out var address) && !IsUnspecified(address);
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

    private static bool IsUnspecified(IPAddress address)
    {
        return address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any);
    }
}
