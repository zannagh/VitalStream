// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net.Http.Json;
using System.Text.Json;
using VitalStream.Authentication.Passkeys;
using VitalStream.Core.Tests;

namespace VitalStream.Web.Tests.Identity;

/// <summary>
/// Runs the passkey flows (claim, sign-in) with all log levels on and checks that none of the secrets it handled (setup token, session
/// cookies, ceremony handles, credential ids, challenges) or the client-chosen name reaches a log line or a span.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PasskeyCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task SignInFlows_LeaveNoSecretInLogsOrSpans()
    {
        await using var host = IdentityHost.Start();
        using var authenticator = new SoftwareAuthenticator();
        using var browser = host.NewBrowser();
        var secrets = new List<string> { Marker, await host.SetupTokenAsync() };

        var claim = await PasskeyFlows.StartClaimAsync(browser, secrets[1], $"Owner {Marker}");
        Remember(secrets, claim, browser);
        (await PasskeyFlows.FinishRegistrationAsync(browser, authenticator, claim)).EnsureSuccessStatusCode();
        secrets.Add(browser.Session!);

        var login = await PasskeyFlows.StartLoginAsync(browser);
        Remember(secrets, login, browser);
        (await PasskeyFlows.FinishLoginAsync(browser, authenticator, login)).EnsureSuccessStatusCode();
        secrets.Add(browser.Session!);
        secrets.Add(SoftwareAuthenticator.Encode(authenticator.CredentialId));
        secrets.Add(SoftwareAuthenticator.Encode(authenticator.UserHandle!));

        var sessions = await (await browser.GetAsync("/auth/sessions")).Content.ReadFromJsonAsync<JsonElement>();
        var other = sessions.EnumerateArray().First().GetProperty("id").GetGuid();
        await browser.DeleteAsync($"/auth/sessions/{other}");
        await browser.PostAsync("/auth/register", new { ceremony = Marker, credential = new { id = Marker } });
        await browser.PostAsync("/auth/logout");
        await host.Factory.DisposeAsync();

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced at all.
        Assert.Contains("/auth/register", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/auth/login", host.Spans.Text, StringComparison.Ordinal);
        Assert.Contains("Microsoft.EntityFrameworkCore", host.Logs.Text, StringComparison.Ordinal);
    }

    private static void Remember(List<string> secrets, JsonElement started, Browser browser)
    {
        secrets.Add(browser.Cookie(CeremonyCookie.Name)!);
        secrets.Add(started.GetProperty("ceremony").GetString()!);
        secrets.Add(started.GetProperty("options").GetProperty("challenge").GetString()!);
    }
}
