// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// Runs the session endpoints with all log levels on and checks that none of the secrets they handle (setup token,
/// session cookies, planted cookie values) reaches a log line or a span.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class IdentityCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task SessionFlows_LeaveNoSecretInLogsOrSpans()
    {
        await using var host = IdentityHost.Start();
        var secrets = new List<string> { Marker, await host.SetupTokenAsync() };
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        secrets.Add(browser.Session!);
        secrets.Add(other.Session!);

        await browser.GetAsync("/auth/me");
        var sessions = await (await browser.GetAsync("/auth/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        var otherId = sessions.EnumerateArray().Single(s => !s.GetProperty("current").GetBoolean()).GetProperty("id");
        await browser.DeleteAsync($"/auth/sessions/{otherId.GetGuid()}");
        await browser.PostAsync("/auth/logout", new { marker = Marker });
        using var planted = host.NewBrowser();
        planted.Session = Marker;
        await planted.GetAsync("/auth/me");
        await host.Factory.DisposeAsync();

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced at all.
        Assert.Contains("/auth/sessions/{id:guid}", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/auth/logout", host.Spans.Text, StringComparison.Ordinal);
        Assert.Contains("Microsoft.EntityFrameworkCore", host.Logs.Text, StringComparison.Ordinal);
    }
}
