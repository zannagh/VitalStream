// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;

namespace VitalStream.Authentication.Webhooks;

/// <summary>
/// Opens the connection of a delivery. The name is resolved here, every resolved address must be allowed, and the socket
/// connects to exactly those addresses, so a name that changes its answer between check and use (DNS rebinding) gains
/// nothing.
/// </summary>
public sealed class WebhookConnector(
    Func<string, CancellationToken, Task<IPAddress[]>> resolve,
    Func<IPAddress, bool> allowed)
{
    public static WebhookConnector Production { get; } = new(Dns.GetHostAddressesAsync, PublicAddresses.IsPublic);

    /// <summary>The allowed addresses of <paramref name="host"/>.</summary>
    /// <exception cref="AddressRefusedException">There is none, or one of them is refused.</exception>
    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await resolve(host, cancellationToken);
        }
        catch (SocketException)
        {
            throw new AddressRefusedException();
        }

        return addresses.Length > 0 && addresses.All(allowed) ? addresses : throw new AddressRefusedException();
    }

    public async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var addresses = await ResolveAsync(context.DnsEndPoint.Host, cancellationToken);
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
