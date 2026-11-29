// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// The network a credential is used from, as stored: an IPv4 address truncated to /24, an IPv6 address to /48
/// (IPv4-mapped addresses count as IPv4). Coarse enough not to pin down one subscriber, fine enough to notice a
/// credential turning up somewhere new.
/// </summary>
public static class CredentialNetwork
{
    public const string Unknown = "unknown";

    public static string Of(IPAddress? address)
    {
        if (address is null)
        {
            return Unknown;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bits = address.AddressFamily == AddressFamily.InterNetworkV6 ? 48 : 24;
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, bits / 8, bytes.Length - (bits / 8));
        return $"{new IPAddress(bytes)}/{bits}";
    }
}
