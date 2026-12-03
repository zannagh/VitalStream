// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;
using VitalStream.Authentication;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Data;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// The real web host on its own throwaway Postgres database, with a hand-moved clock and captured logs and spans. The
/// setup token is read from the file the host writes, as an operator would.
/// </summary>
internal sealed class IdentityHost : IAsyncDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-test-" + Guid.NewGuid().ToString("N"));

    private IdentityHost(Action<IServiceCollection>? configure, params (string Key, string Value)[] settings)
    {
        Database = PostgresTestDatabase.Create();
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres(Database.ConnectionString);
        Contexts = new BoundContextFactory(options.Options);
        TokenFile = Path.Combine(directory, "setup-token");
        AnchorFile = Path.Combine(directory, "manifest-anchors.json");
        DeviceGrantFile = Path.Combine(directory, "device-grants.json");
        WriteGrantFile = Path.Combine(directory, "write-grants.json");
        Factory = TestHost.Create("Production", settings)
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:VitalStream", Database.ConnectionString);
                builder.UseSetting("VitalStream:Setup:TokenFile", TokenFile);
                builder.UseSetting("VitalStream:Keys:AnchorFile", AnchorFile);
                builder.UseSetting("VitalStream:Keys:DeviceGrantFile", DeviceGrantFile);
                builder.UseSetting("VitalStream:Keys:WriteGrantFile", WriteGrantFile);
                builder.UseSetting("Logging:LogLevel:Default", "Trace");
                builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace");
                builder.UseSetting("Logging:LogLevel:Microsoft.EntityFrameworkCore", "Trace");
                builder.ConfigureTestServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
                    services.Replace(ServiceDescriptor.Singleton(new KdfPolicy(KdfParameters.Floor)));
                    Logs.Register(services);
                    services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(Spans));
                    configure?.Invoke(services);
                });
            });
    }

    public PostgresTestDatabase Database { get; }

    /// <summary>Gets contexts on the same database for arranging and checking rows directly.</summary>
    public BoundContextFactory Contexts { get; }

    public WebApplicationFactory<Program> Factory { get; }

    public TestClock Clock { get; } = new();

    public LogCapture Logs { get; } = new();

    public SpanCapture Spans { get; } = new();

    public string TokenFile { get; }

    public string AnchorFile { get; }

    public string DeviceGrantFile { get; }

    public string WriteGrantFile { get; }

    /// <summary>Gets the host's keyed token hash, to arrange or check stored session and code rows.</summary>
    public TokenHashes TokenHashes => Factory.Services.GetRequiredService<TokenHashes>();

    public static IdentityHost Start(params (string Key, string Value)[] settings) => Start(null, settings);

    /// <summary>The host with services replaced by the test.</summary>
    public static IdentityHost Start(Action<IServiceCollection>? configure, params (string Key, string Value)[] settings)
    {
        var host = new IdentityHost(configure, settings);
        host.Factory.StartServer();

        // The anchor check decides once, against the empty database, that this is a fresh instance; a test seeding
        // accounts before it ran would make it take them for a lost anchor file and stop the host.
        host.Factory.Services.GetServices<IHostedService>().OfType<AnchorFileCheck>().Single().ExecuteTask?.Wait();

        // The one-time tagging of sign-in rows too: still running, it would tag a row the test plants as untagged.
        host.Factory.Services.GetRequiredService<RowTagUpgrade>().ExecuteTask?.Wait();
        return host;
    }

    public Browser NewBrowser()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            AllowAutoRedirect = false,
            BaseAddress = new Uri(TestHost.PublicOrigin),
        });
        return new Browser(client);
    }

    /// <summary>The token the host wrote at start, once it is there.</summary>
    public async Task<string> SetupTokenAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!File.Exists(TokenFile) || new FileInfo(TokenFile).Length == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), limit.Token);
        }

        return (await File.ReadAllTextAsync(TokenFile)).Trim();
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        Database.Dispose();
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
