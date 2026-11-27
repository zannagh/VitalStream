// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Options;

namespace VitalStream.Web.Hosting;

/// <summary>Outside Development, stops a host that listens without TLS and has no trusted proxy in front.</summary>
public sealed class TransportGuard(IServer server, IHostEnvironment environment, IOptions<HostingOptions> options)
    : IHostedLifecycleService
{
    public static bool IsAcceptable(IEnumerable<string> addresses, bool hasTrustedProxy)
    {
        return hasTrustedProxy ||
               addresses.All(address => address.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Runs after the server is listening, because only then are the real addresses known.</summary>
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
        if (!environment.IsDevelopment() && !IsAcceptable(addresses, options.Value.TrustedProxies.Count > 0))
        {
            // This type, so that the crash report prints the message.
            throw new OptionsValidationException(
                Options.DefaultName,
                typeof(HostingOptions),
                ["Refusing to run without TLS: configure an https endpoint or VitalStream:Hosting:TrustedProxies."]);
        }

        return Task.CompletedTask;
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
