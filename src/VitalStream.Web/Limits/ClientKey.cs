// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;

namespace VitalStream.Web.Limits;

/// <summary>
/// The rate-limit keys of a client address, finest first. An IPv4 address is one key (/32). An IPv6 address is its /64,
/// which is what a single subscriber usually gets, then its /48 and /32: under table pressure the limiter falls back to
/// the coarser ones, so a flood from one large IPv6 allocation ends up sharing one window. IPv4-mapped IPv6 addresses
/// count as IPv4.
/// </summary>
public static class ClientKey
{
    public const string Unknown = "unknown";

    public static IReadOnlyList<string> For(IPAddress? address)
    {
        if (address is null)
        {
            return [Unknown];
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return [address.ToString()];
        }

        return [Prefix(address, 64), Prefix(address, 48), Prefix(address, 32)];
    }

    private static string Prefix(IPAddress address, int bits)
    {
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, bits / 8, 16 - (bits / 8));
        return $"{new IPAddress(bytes)}/{bits}";
    }
}
