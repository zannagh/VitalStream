// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Web.Configuration;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Tests;

public sealed class ServerSettingsTests
{
    [Fact]
    public async Task PublicSignUp_IsOffByDefault()
    {
        await using var factory = TestHost.Create();

        Assert.False(factory.Services.GetRequiredService<IOptions<SignUpOptions>>().Value.PublicEnabled);
    }

    [Fact]
    public async Task PublicSignUp_CanBeTurnedOn()
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:SignUp:PublicEnabled", "true"));

        Assert.True(factory.Services.GetRequiredService<IOptions<SignUpOptions>>().Value.PublicEnabled);
    }

    [Fact]
    public async Task PhoneMoves_AreOffByDefault_AndTheAllowlistBindsFromConfiguration()
    {
        await using (var closed = TestHost.Create())
        {
            Assert.Empty(closed.Services.GetRequiredService<IOptions<PhoneMoveOptions>>().Value.AllowedAccounts);
        }

        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        await using var factory = TestHost.Create(settings:
        [
            ("VitalStream:PhoneMoves:AllowedAccounts:0", first.ToString()),
            ("VitalStream:PhoneMoves:AllowedAccounts:1", second.ToString()),
        ]);

        var options = factory.Services.GetRequiredService<IOptions<PhoneMoveOptions>>().Value;
        Assert.Equal([first, second], options.AllowedAccounts);
        Assert.True(options.Allows(second));
        Assert.False(options.Allows(Guid.NewGuid()));
    }

    [Fact]
    public async Task PublicSignUp_WithAnUnreadableValue_StopsTheHost()
    {
        await using var factory = TestHost.Create(settings: ("VitalStream:SignUp:PublicEnabled", "yes please"));

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Theory]
    [InlineData(null, null, 256, 64)]
    [InlineData("1000", "5", 1000, 5)]
    public async Task ConnectionLimits_HaveDefaultsAndCanBeConfigured(
        string? total,
        string? upgraded,
        long expectedTotal,
        long expectedUpgraded)
    {
        (string, string)[] settings = total is null
            ? []
            :
            [
                ("VitalStream:Hosting:MaxConcurrentConnections", total),
                ("VitalStream:Hosting:MaxConcurrentUpgradedConnections", upgraded!),
            ];
        await using var factory = TestHost.Create(settings: settings);

        var hosting = factory.Services.GetRequiredService<IOptions<HostingOptions>>().Value;
        var limits = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;

        // The total is applied per public listener, not by Kestrel; ConnectionLimitTests shows it working.
        Assert.Equal(expectedTotal, hosting.MaxConcurrentConnections);
        Assert.Null(limits.MaxConcurrentConnections);
        Assert.Equal(expectedUpgraded, limits.MaxConcurrentUpgradedConnections);
    }

    [Theory]
    [InlineData(2 * 1024 * 1024, HttpStatusCode.OK)]
    [InlineData((2 * 1024 * 1024) + 1, HttpStatusCode.RequestEntityTooLarge)]
    public async Task RealServer_LimitsBodiesAndHidesItsName(int bytes, HttpStatusCode expected)
    {
        await using var factory = TestHost.Create("Development", TestHost.AnyPort)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(
                services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ProbeStartupFilter>()));
        factory.UseKestrel();
        factory.StartServer();

        // Wait for the server's verdict before uploading; with the default of one second a slow run sends the body
        // into a connection the server is already closing.
        using var handler = new SocketsHttpHandler { Expect100ContinueTimeout = TimeSpan.FromSeconds(30) };
        using var client = new HttpClient(handler) { BaseAddress = factory.ClientOptions.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/probe/body", UriKind.Relative));
        request.Headers.Host = new Uri(TestHost.DevelopmentOrigin).Host;
        request.Headers.Add("Origin", TestHost.DevelopmentOrigin);
        request.Headers.ExpectContinue = true;
        request.Content = new ByteArrayContent(new byte[bytes]);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using var response = await client.SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
        Assert.False(response.Headers.Contains("Server"));
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
    }
}
