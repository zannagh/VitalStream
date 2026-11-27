// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace VitalStream.Web.Tests;

public sealed class TraceContextTests
{
    private const string CallerTraceId = "0af7651916cd43dd8448eb211c80319c";

    private const string CallerSpanId = "b7ad6b7169203331";

    [Theory]
    [InlineData("traceparent", "00-" + CallerTraceId + "-" + CallerSpanId + "-01")]
    [InlineData("Request-Id", "|" + CallerTraceId + "." + CallerSpanId + ".")]
    public async Task IncomingTraceContextAndBaggage_AreIgnored(string header, string value)
    {
        var logs = new LogCapture();
        await using var factory = TestHost.Create()
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                logs.Register(services);
                services.AddSingleton<IStartupFilter, ProbeStartupFilter>();
            }));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/probe/ambient", UriKind.Relative));
        request.Headers.TryAddWithoutValidation(header, value);
        request.Headers.TryAddWithoutValidation("tracestate", "vendor=caller");
        request.Headers.TryAddWithoutValidation("baggage", "chosen=caller");
        request.Headers.TryAddWithoutValidation("Correlation-Context", "chosen=caller");

        using var response = await client.SendAsync(request);
        var ambient = await response.Content.ReadAsStringAsync();

        Assert.StartsWith("trace=", ambient, StringComparison.Ordinal);
        Assert.DoesNotContain(CallerTraceId, ambient, StringComparison.Ordinal);
        Assert.DoesNotContain(CallerSpanId, ambient, StringComparison.Ordinal);
        Assert.DoesNotContain("caller", ambient, StringComparison.Ordinal);
        Assert.Contains("\"traceId\":", logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(CallerTraceId, logs.Text, StringComparison.Ordinal);
    }
}
