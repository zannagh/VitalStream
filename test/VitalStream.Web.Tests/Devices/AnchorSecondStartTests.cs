// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// A server restarted on its own volume and database starts, claimed or not; one whose anchor file is gone, blanked or
/// from another server's volume does not, whatever the database shows.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AnchorSecondStartTests
{
    private const string Refuse = "VitalStream:Keys:RefuseStartWithoutAnchorFile";

    private const string Stopping = "Stopping: the manifest anchor file is missing";

    [PostgresFact]
    public async Task Unclaimed_ItStartsAgain_AndCanBeClaimed()
    {
        await using var host = IdentityHost.Start((Refuse, "true"));

        await using var second = await RestartAsync(host);

        AssertRuns(host);
        await using var third = await RestartAsync(host, second);
        AssertRuns(host);
        using var owner = new SoftwareAuthenticator();
        using var claimed = await PasskeyFlows.ClaimAsync(BrowserOf(third), owner, await host.SetupTokenAsync());
        Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
    }

    [PostgresFact]
    public async Task ClaimedWithoutAManifest_ItStartsAgain()
    {
        await using var host = IdentityHost.Start((Refuse, "true"));
        await ClaimAsync(host);

        await using var second = await RestartAsync(host);

        AssertRuns(host);
    }

    [PostgresTheory]
    [InlineData(null)]
    [InlineData("{}")]
    public async Task Claimed_AMissingOrBlankedFileIsRefused_AlsoWithTheRowsDeleted(string? content)
    {
        await using var host = IdentityHost.Start((Refuse, "true"));
        await ClaimAsync(host);
        await using (var context = host.Contexts.For(null))
        {
            await context.Users.IgnoreQueryFilters().ExecuteDeleteAsync();
        }

        File.Delete(host.AnchorFile);
        if (content is not null)
        {
            await File.WriteAllTextAsync(host.AnchorFile, content);
        }

        await using var second = await RestartAsync(host);

        AssertRefused(host);
        Assert.Equal(content is not null, File.Exists(host.AnchorFile));
    }

    [PostgresFact]
    public async Task Unclaimed_AMissingFileIsRefused()
    {
        await using var host = IdentityHost.Start((Refuse, "true"));
        File.Delete(host.AnchorFile);

        await using var second = await RestartAsync(host);

        AssertRefused(host);
        Assert.False(File.Exists(host.AnchorFile));
    }

    [PostgresFact]
    public async Task VolumeOfAServerNobodyClaimed_IsRefusedForADatabaseWithAccounts_AndTagsNoRows()
    {
        await using var host = IdentityHost.Start((Refuse, "true"));
        File.Delete(host.Factory.Services.GetRequiredService<RowTagUpgrade>().MarkerPath);
        using var planted = new SoftwareAuthenticator();
        await PasskeyFlows.SeedAccountAsync(host, planted, tagged: false);

        await using var second = await RestartAsync(host);

        AssertRefused(host);
        await using var context = host.Contexts.For(null);
        Assert.Null((await context.Passkeys.IgnoreQueryFilters().SingleAsync()).RowMac);
    }

    private static async Task ClaimAsync(IdentityHost host)
    {
        using var owner = new SoftwareAuthenticator();
        using var claimed = await PasskeyFlows.ClaimAsync(host.NewBrowser(), owner, await host.SetupTokenAsync());
        Assert.Equal(HttpStatusCode.OK, claimed.StatusCode);
    }

    // Stops the running host and starts another one on the same files and database.
    private static async Task<WebApplicationFactory<Program>> RestartAsync(IdentityHost host, WebApplicationFactory<Program>? running = null)
    {
        await (running ?? host.Factory).Services.GetRequiredService<IHost>().StopAsync();
        File.Delete(host.TokenFile);
        var next = host.Factory.WithWebHostBuilder(_ => { });
        try
        {
            next.StartServer();
            await next.Services.GetServices<IHostedService>().OfType<AnchorFileCheck>().Single().ExecuteTask!;
        }
        catch (ObjectDisposedException)
        {
            // A host that stops itself disposes its services, maybe before they are read here.
        }

        return next;
    }

    private static Browser BrowserOf(WebApplicationFactory<Program> factory) => new(factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = false,
        AllowAutoRedirect = false,
        BaseAddress = new Uri(TestHost.PublicOrigin),
    }));

    private static void AssertRuns(IdentityHost host)
    {
        Assert.DoesNotContain(Stopping, host.Logs.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(host.AnchorFile + ".lost"));
    }

    private static void AssertRefused(IdentityHost host)
    {
        Assert.Contains(Stopping, host.Logs.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(host.AnchorFile + ".lost"));
    }
}
