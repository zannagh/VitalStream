// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using VitalStream.Web.Tests.Ui;
using VitalStream.Web.Tests.Webhooks;

namespace VitalStream.Web.Tests.Api;

/// <summary>The "fetch and decrypt" examples of the docs, run as they stand against a server that answers the recorded pages.</summary>
public sealed class ApiSnippetTests : IAsyncLifetime
{
    private const string Token = "synthetic-token";

    private const string PythonDriver = """
        import json, sys
        sys.path.insert(0, sys.argv[1])
        import fetch
        base, token, key, kind = json.load(sys.stdin)
        print(json.dumps([p.decode() for _, p in fetch.samples(base, token, key, kind)]))
        """;

    private const string NodeDriver = """
        const { samples } = await import(process.env.FETCH);
        let text = ""; for await (const part of process.stdin) text += part;
        const all = [];
        for await (const { payload } of samples(...JSON.parse(text))) all.push(payload.toString());
        console.log(JSON.stringify(all));
        """;

    private readonly ApiVector vector = ApiVector.Load();
    private readonly HttpListener server = new();
    private Task serving = Task.CompletedTask;

    private static string Snippets => Path.Combine(RepositoryPaths.Root(), "docs", "snippets");

    private string Base { get; set; } = string.Empty;

    private string Input => JsonSerializer.Serialize(new[] { Base, Token, vector.PrivateKey, vector.Type });

    public Task InitializeAsync()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            Base = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }

        server.Prefixes.Add(Base + "/");
        server.Start();
        serving = ServeAsync();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        server.Stop();
        await serving;
        server.Close();
    }

    [Fact]
    public async Task CSharp_FetchesAndOpensEveryPage()
    {
        using var http = new HttpClient();
        var opened = new List<string>();
        await foreach (var (_, payload) in new ApiClient(http, Base, Token, vector.PrivateKey).SamplesAsync(vector.Type))
        {
            opened.Add(Encoding.UTF8.GetString(payload!));
        }

        Assert.Equal(vector.Payloads, opened);
    }

    [ToolFact("node", "--version")]
    public async Task JavaScript_FetchesAndOpensEveryPage() =>
        Assert.Equal(vector.Payloads, await RunAsync("node", "--input-type=module", "-e", NodeDriver));

    [ToolFact("python3", "-c", "import cryptography")]
    public async Task Python_FetchesAndOpensEveryPage() =>
        Assert.Equal(vector.Payloads, await RunAsync(Environment.GetEnvironmentVariable("VITALSTREAM_TEST_PYTHON") ?? "python3", "-B", "-I", "-c", PythonDriver, Snippets));

    // The second page for the cursor of the first, and only with the token and the type asked for.
    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await server.GetContextAsync();
                var query = context.Request.QueryString;
                using var first = JsonDocument.Parse(vector.Pages[0]);
                var ok = context.Request.Headers["Authorization"] == "Bearer " + Token && query["type"] == vector.Type && context.Request.Url!.AbsolutePath == "/api/v1/samples";
                var page = query["cursor"] is null ? 0 : query["cursor"] == first.RootElement.GetProperty("nextCursor").GetString() ? 1 : -1;
                context.Response.StatusCode = ok && page >= 0 ? 200 : 400;
                context.Response.Close(ok && page >= 0 ? Encoding.UTF8.GetBytes(vector.Pages[page]) : [], willBlock: true);
            }
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
        {
            // Stopped.
        }
    }

    private async Task<string[]> RunAsync(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["FETCH"] = new Uri(Path.Combine(Snippets, "fetch.mjs")).AbsoluteUri;
        using var process = Process.Start(start)!;
        await process.StandardInput.WriteAsync(Input);
        process.StandardInput.Close();
        var errors = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return JsonSerializer.Deserialize<string[]>(output)!;
    }
}
