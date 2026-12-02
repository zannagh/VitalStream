// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VitalStream.Web.Tests;

/// <summary>Builds the real web host with an environment and settings chosen by the test.</summary>
internal static class TestHost
{
    public const string PublicOrigin = "https://vitalstream.test";

    /// <summary>Development refuses an https origin, so it gets this one.</summary>
    public const string DevelopmentOrigin = "http://vitalstream.test";

    /// <summary>
    /// A database that refuses connections at once. The host needs a connection string to start, and requests that never
    /// reach the database do not care; tests that do use <c>PostgresHost</c>.
    /// </summary>
    public const string UnreachableDatabase = "Host=127.0.0.1;Port=1;Username=vitalstream_test;Timeout=1";

    /// <summary>For tests on a real server: any free port. Without it the host may try the default port.</summary>
    public static readonly (string Key, string Value) AnyPort = ("urls", "http://127.0.0.1:0");

    private static readonly ConditionalWeakTable<WebApplicationFactory<Program>, StartRefusal> Refusals = new();

    public static string OriginFor(string environment)
    {
        return environment == "Development" ? DevelopmentOrigin : PublicOrigin;
    }

    /// <summary>The factory's clients address the host by its public origin.</summary>
    public static WebApplicationFactory<Program> Create(
        string environment = "Production",
        params (string Key, string Value)[] settings)
    {
        var refusal = new StartRefusal();
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(refusal));
            builder.UseSetting("VitalStream:Hosting:PublicOrigin", OriginFor(environment));
            builder.UseSetting("ConnectionStrings:VitalStream", UnreachableDatabase);
            builder.UseSetting("VitalStream:Keys:File", TestKeyFile.Path);
            builder.UseSetting("VitalStream:Keys:AnchorFile", TestKeyFile.AnchorPath);
            builder.UseSetting("VitalStream:Keys:DeviceGrantFile", TestKeyFile.DeviceGrantPath);
            builder.UseSetting("VitalStream:Keys:WriteGrantFile", TestKeyFile.WriteGrantPath);
            builder.UseSetting("VitalStream:Keys:DataProtectionDirectory", TestKeyFile.DataProtectionPath);
            builder.UseSetting("VitalStream:Keys:AllowUnlockedMemory", "true");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
        factory.ClientOptions.BaseAddress = new Uri(OriginFor(environment));
        Refusals.Add(factory, refusal);
        return factory;
    }

    /// <summary>
    /// Starts a host made by <see cref="Create"/> that must refuse to start, and returns the refusal. It is read from the
    /// host's own log, because the factory may throw an ObjectDisposedException in its place (see <see cref="StartRefusal"/>).
    /// </summary>
    public static TException RefusedStart<TException>(WebApplicationFactory<Program> factory)
        where TException : Exception
    {
        Exception? thrown = null;
        try
        {
            factory.StartServer();
        }
        catch (Exception exception)
        {
            thrown = exception;
        }

        var refusal = Refusals.TryGetValue(factory, out var capture) ? capture.Logged : null;
        return Assert.IsType<TException>(refusal ?? thrown);
    }
}
