// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.Apple;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>
/// Runs every Apple flow with all log levels on and checks that nothing they handle (state, nonce, code, tokens, the
/// client secret, the user identifier, addresses, the key) reaches a log line or a span.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AppleCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task AppleFlows_LeaveNothingInLogsOrSpans()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = "000000." + Marker + ".0001";
        await apple.LinkDirectlyAsync(userId, subject);
        using var browser = apple.Host.NewBrowser();
        var (state, nonce) = await AppleHost.StartAsync(browser);
        var secrets = new List<string> { Marker, state, nonce, browser.Cookie(AppleFlowCookie.Name)! };
        var code = apple.Code(subject, nonce, claims => claims["email"] = Marker + "@privaterelay.example");
        secrets.Add(code);

        using (var callback = await AppleHost.CallbackAsync(browser, state, code))
        {
            Assert.Equal("signedin", AppleHost.Outcome(callback));
        }

        secrets.Add(browser.Session!);
        secrets.Add(apple.Apple.TokenRequests.Single()["client_secret"]);
        using (var forged = await AppleHost.CallbackAsync(browser, Marker, Marker))
        {
            Assert.Equal("refused", AppleHost.Outcome(forged));
        }

        var events = JsonSerializer.Serialize(new { type = Marker, sub = subject, email = Marker + "@example.test" });
        var payload = apple.Apple.Sign(new Dictionary<string, object>
        {
            ["iss"] = AppleUrls.Issuer, ["aud"] = FakeApple.BundleId, ["iat"] = apple.Host.Clock.Now.ToUnixTimeSeconds(), ["events"] = events,
        });
        secrets.Add(payload);
        browser.Origin = null;
        (await browser.PostAsync(AppleUrls.NotificationsPath, new { payload })).Dispose();
        await apple.Host.Factory.DisposeAsync();

        secrets.Add(apple.Apple.ClientKeyPem.Split('\n')[1]);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, apple.Host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, apple.Host.Spans.Text, StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced, and an unknown event type is logged as "other".
        Assert.Contains(AppleUrls.CallbackPath, apple.Host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains(AppleUrls.CallbackPath, apple.Host.Spans.Text, StringComparison.Ordinal);
        Assert.Contains("\"EventType\":\"other\"", apple.Host.Logs.Text, StringComparison.Ordinal);
    }
}
