// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace VitalStream.Web.Tests;

/// <summary>One line per request in production, from the route template alone; health probes only at Debug.</summary>
public sealed class RequestLogTests
{
    private const string Marker = "vsrequestlog4k2m";

    private readonly LogCapture logs = new();

    [Fact]
    public async Task Request_LogsOneLineWithoutQueryBodyOrHeaders()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/sync/v1/batches?q={Marker}", UriKind.Relative));
        request.Content = new StringContent(Marker, Encoding.UTF8, "application/json");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {Marker}");
        request.Headers.TryAddWithoutValidation("User-Agent", Marker);

        using var response = await client.SendAsync(request);

        var lines = logs.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("\"RouteTemplate\"", StringComparison.Ordinal))
            .ToList();
        var line = Assert.Single(lines);
        Assert.Contains("\"level\":\"Information\"", line, StringComparison.Ordinal);
        Assert.Contains("\"RequestMethod\":\"POST\"", line, StringComparison.Ordinal);
        Assert.Contains($"\"StatusCode\":{(int)response.StatusCode}", line, StringComparison.Ordinal);
        Assert.Contains("\"ElapsedMilliseconds\":", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, logs.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Request_LogsTheTemplateNotTheRawPath()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri($"/{Marker}/{Marker}?q={Marker}", UriKind.Relative));

        Assert.Contains("\"RouteTemplate\":\"(unmatched)\"", logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, logs.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HealthProbe_IsLoggedAtDebugOnly()
    {
        await using (var quiet = CreateFactory())
        {
            using var client = quiet.CreateClient();
            using var response = await client.GetAsync(new Uri("/alive?q=" + Marker, UriKind.Relative));
        }

        Assert.DoesNotContain("\"RouteTemplate\"", logs.Text, StringComparison.Ordinal);

        await using var verbose = CreateFactory(("Logging:LogLevel:Default", "Debug"));
        using var debugClient = verbose.CreateClient();
        using var debugResponse = await debugClient.GetAsync(new Uri("/alive?q=" + Marker, UriKind.Relative));

        Assert.Contains("\"level\":\"Debug\"", logs.Text, StringComparison.Ordinal);
        Assert.Contains("\"RouteTemplate\":\"/alive\"", logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, logs.Text, StringComparison.OrdinalIgnoreCase);
    }

    private WebApplicationFactory<Program> CreateFactory(params (string Key, string Value)[] settings)
    {
        return TestHost.Create("Production", settings)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(logs.Register));
    }
}
