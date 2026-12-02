// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Sockets;
using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Tests.Webhooks;

public sealed class WebhookConnectorTests
{
    private static readonly IPAddress Public = IPAddress.Parse("1.1.1.1");

    [Fact]
    public async Task OneRefusedAddressAmongSeveral_RefusesTheName()
    {
        var connector = Resolving(Public, IPAddress.Loopback);

        await Assert.ThrowsAsync<AddressRefusedException>(() => connector.ResolveAsync("mixed.example.test", CancellationToken.None));
    }

    [Fact]
    public async Task ANameThatResolvesToNothing_IsRefused()
    {
        await Assert.ThrowsAsync<AddressRefusedException>(() => Resolving().ResolveAsync("none.example.test", CancellationToken.None));
        var failing = new WebhookConnector((_, _) => throw new SocketException(), PublicAddresses.IsPublic);
        await Assert.ThrowsAsync<AddressRefusedException>(() => failing.ResolveAsync("gone.example.test", CancellationToken.None));
    }

    [Fact]
    public async Task TheAnswerIsCheckedOnEveryUse_SoARebindingNameIsRefused()
    {
        var answers = new Queue<IPAddress>([Public, IPAddress.Parse("169.254.169.254")]);
        var connector = new WebhookConnector((_, _) => Task.FromResult<IPAddress[]>([answers.Dequeue()]), PublicAddresses.IsPublic);

        Assert.Equal([Public], await connector.ResolveAsync("rebinding.example.test", CancellationToken.None));
        await Assert.ThrowsAsync<AddressRefusedException>(() => connector.ResolveAsync("rebinding.example.test", CancellationToken.None));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("10.1.2.3")]
    public async Task ALiteralAddress_IsCheckedWithoutALookup(string host)
    {
        var connector = new WebhookConnector((_, _) => throw new InvalidOperationException("looked up"), PublicAddresses.IsPublic);

        await Assert.ThrowsAsync<AddressRefusedException>(() => connector.ResolveAsync(host, CancellationToken.None));
    }

    private static WebhookConnector Resolving(params IPAddress[] addresses) => new((_, _) => Task.FromResult(addresses), PublicAddresses.IsPublic);
}
