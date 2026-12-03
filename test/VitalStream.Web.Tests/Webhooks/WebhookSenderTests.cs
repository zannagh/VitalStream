// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>The real sender against a TLS server of the test on loopback.</summary>
public sealed class WebhookSenderTests : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 certificate = NewCertificate();
    private int connections;

    public WebhookSenderTests() => listener.Start();

    private WebhookOptions Ports => new() { AllowedPorts = [((IPEndPoint)listener.LocalEndpoint).Port] };

    private string Url => $"https://hooks.example.test:{((IPEndPoint)listener.LocalEndpoint).Port}/in";

    [Fact]
    public async Task ADelivery_ArrivesWithItsHeadersAndBody()
    {
        var served = ServeAsync("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n");
        using var sender = Reaching();

        var result = await sender.SendAsync(Message(), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(204, result.HttpStatus);
        var request = await served;
        Assert.StartsWith("POST /in HTTP/1.1", request, StringComparison.Ordinal);
        Assert.Contains("X-VitalStream-Signature: v1=synthetic", request, StringComparison.Ordinal);
        Assert.Contains("X-VitalStream-Timestamp: 1", request, StringComparison.Ordinal);
        Assert.DoesNotContain("traceparent", request, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("{}", request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARedirect_IsNotFollowed()
    {
        var served = ServeAsync($"HTTP/1.1 302 Found\r\nLocation: {Url}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        using var sender = Reaching();

        var result = await sender.SendAsync(Message(), CancellationToken.None);

        await served;
        Assert.Equal((302, WebhookSendResult.Redirect), (result.HttpStatus, result.Failure));
        Assert.Equal(1, connections);
    }

    [Fact]
    public async Task AnEndlessAnswerBody_IsNotRead()
    {
        var served = ServeAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000000000\r\n\r\npartial");
        using var sender = Reaching();

        var result = await sender.SendAsync(Message(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.Succeeded);
        await served;
    }

    [Fact]
    public async Task HugeAnswerHeaders_AreRefused()
    {
        var served = ServeAsync("HTTP/1.1 200 OK\r\nX-Pad: " + new string('a', 64 * 1024) + "\r\n\r\n");
        using var sender = Reaching();

        Assert.Equal(WebhookSendResult.Connection, (await sender.SendAsync(Message(), CancellationToken.None)).Failure);
        await served;
    }

    [Fact]
    public async Task WithoutATrustedCertificate_NothingIsSent()
    {
        var served = ServeAsync("HTTP/1.1 200 OK\r\n\r\n");
        using var sender = new WebhookSender(Loopback(), new SslClientAuthenticationOptions(), Ports);

        Assert.Equal(WebhookSendResult.Connection, (await sender.SendAsync(Message(), CancellationToken.None)).Failure);
        Assert.Equal(string.Empty, await served);
    }

    [Fact]
    public async Task TheProductionRules_NeverConnectToLoopback()
    {
        using var sender = new WebhookSender(Microsoft.Extensions.Options.Options.Create(Ports));
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        foreach (var host in new[] { "127.0.0.1", "localhost", "[::1]" })
        {
            var result = await sender.SendAsync(Message() with { Url = $"https://{host}:{port}/" }, CancellationToken.None);
            Assert.Equal(WebhookSendResult.Address, result.Failure);
        }

        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task APortThatIsNotAllowed_IsRefused()
    {
        using var sender = new WebhookSender(Loopback(), new SslClientAuthenticationOptions(), new WebhookOptions());

        Assert.Equal(WebhookSendResult.Address, (await sender.SendAsync(Message(), CancellationToken.None)).Failure);
        Assert.False(listener.Pending());
    }

    public void Dispose()
    {
        listener.Stop();
        certificate.Dispose();
    }

    private static WebhookConnector Loopback() => new((_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback]), _ => true);

    private static X509Certificate2 NewCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=hooks.example.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }

    private WebhookMessage Message() => new(Url, Guid.NewGuid(), "ping", "1", "v1=synthetic", "{}"u8.ToArray());

    private WebhookSender Reaching() => new(Loopback(), new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, _, _, _) => true }, Ports);

    // Answers one connection and returns what it received; empty when the handshake failed.
    private async Task<string> ServeAsync(string answer)
    {
        using var tcp = await listener.AcceptTcpClientAsync();
        connections++;
        await using var tls = new SslStream(tcp.GetStream());
        try
        {
            await tls.AuthenticateAsServerAsync(certificate);
            var received = new StringBuilder();
            var buffer = new byte[4096];
            while (!received.ToString().EndsWith("{}", StringComparison.Ordinal))
            {
                var read = await tls.ReadAsync(buffer);
                if (read == 0)
                {
                    break;
                }

                received.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }

            await tls.WriteAsync(Encoding.ASCII.GetBytes(answer));
            return received.ToString();
        }
        catch (Exception exception) when (exception is IOException or System.Security.Authentication.AuthenticationException)
        {
            return string.Empty;
        }
    }
}
