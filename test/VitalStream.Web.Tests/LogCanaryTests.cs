// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Trace;

namespace VitalStream.Web.Tests;

/// <summary>
/// Plants a synthetic marker in every place a request or the code can put data, with all log levels on, and checks
/// that it never shows up in a log line, a span or a response. New request paths belong in this test.
/// </summary>
public sealed class LogCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    private readonly LogCapture logs = new();

    private readonly SpanCapture spans = new();

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Marker_NeverReachesLogsSpansOrResponses(string environment)
    {
        await using var factory = CreateFactory(environment);
        using var client = factory.CreateClient();
        var responses = new StringBuilder();

        foreach (var path in new[] { "/probe/throw", "/probe/bad-request", "/probe/log", "/probe/trace" })
        {
            responses.AppendLine(await SendAsync(client, path, TestHost.OriginFor(environment)));
        }

        responses.AppendLine(await SendAsync(client, $"/{Marker}/{Marker}", TestHost.OriginFor(environment)));
        responses.AppendLine(await SendAsync(client, "/rejected", $"https://{Marker}.test"));

        AssertClean(responses.ToString());

        // Positive controls: without these, an empty capture would pass.
        Assert.Contains("System.InvalidOperationException", logs.Text, StringComparison.Ordinal);
        Assert.Contains("System.FormatException", logs.Text, StringComparison.Ordinal);
        Assert.Contains("VitalStream.Probe", logs.Text, StringComparison.Ordinal);
        Assert.Contains("\"StatusCode\":500", logs.Text, StringComparison.Ordinal);
        Assert.Contains("http.response.status_code=500", spans.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET /" + Marker + " NOT-HTTP/" + Marker + "\r\n\r\n")]
    [InlineData("GET / HTTP/1.1\r\nHost: vitalstream.test\r\nBad Header " + Marker + "\r\n\r\n")]
    [InlineData("POST /probe/log HTTP/1.1\r\nHost: vitalstream.test\r\nContent-Length: " + Marker + "\r\n\r\n")]
    [InlineData("GET /?v=" + Marker + " HTTP/1.1\r\nHost: " + Marker + "/..\r\nConnection: close\r\n\r\n")]
    [InlineData("POST /probe/log HTTP/1.1\r\nHost: vitalstream.test\r\nTransfer-Encoding: chunked\r\nOrigin: " +
        TestHost.DevelopmentOrigin + "\r\nConnection: close\r\n\r\n" + Marker + "\r\n")]
    public async Task MalformedRequestOnRealServer_LeavesNoMarker(string request)
    {
        await using var factory = CreateFactory("Development");
        factory.UseKestrel();
        factory.StartServer();
        var address = factory.ClientOptions.BaseAddress;

        using var connection = new TcpClient();
        await connection.ConnectAsync("127.0.0.1", address.Port);
        await using var stream = connection.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        connection.Client.Shutdown(SocketShutdown.Send);
        using var reader = new StreamReader(stream);
        var response = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        await factory.DisposeAsync();

        AssertClean(response);
        Assert.Contains("Microsoft.AspNetCore.Server.Kestrel", logs.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllowListProvider_IsTheOnlyLogProvider()
    {
        await using var factory = CreateFactory("Development");

        // TestHost adds one provider of its own, which only remembers how a refused start failed.
        var provider = Assert.Single(factory.Services.GetServices<ILoggerProvider>().Where(p => p is not StartRefusal));

        Assert.IsType<Logging.AllowListLoggerProvider>(provider);
    }

    private static async Task<string> SendAsync(HttpClient client, string path, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"{path}?q={Marker}", UriKind.Relative));
        request.Content = new StringContent(Marker, Encoding.UTF8, "application/json");
        foreach (var name in new[] { "User-Agent", "Authorization", "Cookie", "Referer", "X-Request-Id", "baggage" })
        {
            request.Headers.TryAddWithoutValidation(name, $"{Marker}={Marker}");
        }

        request.Headers.TryAddWithoutValidation("tracestate", $"{Marker}={Marker}");
        request.Headers.TryAddWithoutValidation("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        using var response = await client.SendAsync(request);
        return $"{response} {await response.Content.ReadAsStringAsync()}";
    }

    private WebApplicationFactory<Program> CreateFactory(string environment)
    {
        return TestHost.Create(
                environment,
                TestHost.AnyPort,
                ("VitalStream:Hosting:TrustedProxies:0", "127.0.0.1"),
                ("Logging:LogLevel:Default", "Trace"),
                ("Logging:LogLevel:Microsoft.AspNetCore", "Trace"))
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                logs.Register(services);
                services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ProbeStartupFilter>();
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(spans));
            }));
    }

    private void AssertClean(string responses)
    {
        Assert.DoesNotContain(Marker, logs.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Marker, spans.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Marker, responses, StringComparison.OrdinalIgnoreCase);
    }
}
