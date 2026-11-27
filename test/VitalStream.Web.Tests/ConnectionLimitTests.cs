// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;

namespace VitalStream.Web.Tests;

/// <summary>
/// On a real server with a public and a health port: idle connections must never keep a probe on the health port
/// from being answered, or the container is restarted over and over.
/// </summary>
public sealed class ConnectionLimitTests
{
    private const int Limit = 2;

    [Fact]
    public async Task PublicPort_IsLimited_AndCannotStarveTheHealthPort()
    {
        var (publicPort, healthPort) = FreePorts();
        await using var factory = StartHost(publicPort, healthPort);
        using var first = await OpenAndUseAsync(publicPort);
        using var second = await OpenAndUseAsync(publicPort);

        using var overLimit = await ConnectAsync(publicPort);

        Assert.Empty(await RequestAsync(overLimit, "/alive"));
        Assert.StartsWith("HTTP/1.1 200", await ProbeAsync(healthPort, "/alive"), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 200", await ProbeAsync(healthPort, "/health"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthPort_HasNoLimit()
    {
        var (publicPort, healthPort) = FreePorts();
        await using var factory = StartHost(publicPort, healthPort);
        var idle = new List<TcpClient>();
        for (var i = 0; i < Limit * 3; i++)
        {
            idle.Add(await OpenAndUseAsync(healthPort));
        }

        var probe = await ProbeAsync(healthPort, "/health");

        idle.ForEach(connection => connection.Dispose());
        Assert.StartsWith("HTTP/1.1 200", probe, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosedConnections_FreeTheirPlace()
    {
        var (publicPort, healthPort) = FreePorts();
        await using var factory = StartHost(publicPort, healthPort);
        for (var i = 0; i < Limit * 3; i++)
        {
            // The server notices a closed connection a moment later, so allow it to catch up.
            var answer = string.Empty;
            for (var attempt = 0; attempt < 100 && answer.Length == 0; attempt++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(attempt * 2));
                answer = await ProbeAsync(publicPort, "/alive");
            }

            Assert.StartsWith("HTTP/1.1 200", answer, StringComparison.Ordinal);
        }
    }

    private static WebApplicationFactory<Program> StartHost(int publicPort, int healthPort)
    {
        var factory = TestHost.Create(
            "Development",
            ("urls", FormattableString.Invariant($"http://127.0.0.1:{publicPort};http://127.0.0.1:{healthPort}")),
            ("VitalStream:Hosting:HealthPort", healthPort.ToString(CultureInfo.InvariantCulture)),
            ("VitalStream:Hosting:MaxConcurrentConnections", Limit.ToString(CultureInfo.InvariantCulture)));
        factory.UseKestrel();
        factory.StartServer();
        return factory;
    }

    private static (int First, int Second) FreePorts()
    {
        // Both are held at once, so that they differ.
        using var first = new TcpListener(IPAddress.Loopback, 0);
        using var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        return (((IPEndPoint)first.LocalEndpoint).Port, ((IPEndPoint)second.LocalEndpoint).Port);
    }

    private static async Task<TcpClient> ConnectAsync(int port)
    {
        var connection = new TcpClient();
        await connection.ConnectAsync(IPAddress.Loopback, port);
        return connection;
    }

    /// <summary>Opens a connection, proves the server took it, and leaves it idle.</summary>
    private static async Task<TcpClient> OpenAndUseAsync(int port)
    {
        var connection = await ConnectAsync(port);
        Assert.StartsWith("HTTP/1.1 200", await RequestAsync(connection, "/alive"), StringComparison.Ordinal);
        return connection;
    }

    private static async Task<string> ProbeAsync(int port, string path)
    {
        using var connection = await ConnectAsync(port);
        return await RequestAsync(connection, path);
    }

    /// <summary>Returns the start of the response, or nothing when the server closed the connection.</summary>
    private static async Task<string> RequestAsync(TcpClient connection, string path)
    {
        var buffer = new byte[2048];
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var stream = connection.GetStream();
            var request = $"GET {path} HTTP/1.1\r\nHost: vitalstream.test\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request), limit.Token);
            var read = await stream.ReadAsync(buffer, limit.Token);
            return Encoding.ASCII.GetString(buffer, 0, read);
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }
}
