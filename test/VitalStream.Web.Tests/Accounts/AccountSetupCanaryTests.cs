// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Runs account setup with all log levels on and checks that no passphrase, offer token, recovery code, pepper or
/// queue-signing seed reaches a log line, a span or a refusal's body.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AccountSetupCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task Setup_LeavesNoSecretInLogsSpansOrRefusals()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var refusals = new StringBuilder();
        foreach (var body in new[] { Body(Marker), Body(Marker + " Lantern-orbit 3 fizzled", consent: false), Body(Marker, Marker) })
        {
            refusals.Append(await (await browser.PostAsync("/account/setup", body)).Content.ReadAsStringAsync());
        }

        var (rejected, _, firstCode) = await StartWithOfferAsync(browser);
        refusals.Append(await (await ConfirmAsync(browser, Marker)).Content.ReadAsStringAsync());
        var (passphrase, code) = await SetUpAsync(browser);
        await host.Factory.DisposeAsync();

        var secrets = new List<string> { Marker, rejected, passphrase, firstCode, code, code.Replace("-", string.Empty, StringComparison.Ordinal) };
        secrets.AddRange(File.ReadAllLines(TestKeyFile.Path).Skip(1).Select(line => line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..]));
        secrets.AddRange(secrets.Skip(secrets.Count - 2).Select(b64 => Convert.ToHexString(Convert.FromBase64String(b64))).ToList());
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, refusals.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced at all.
        Assert.Contains("/account/setup/confirm", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/setup", host.Spans.Text, StringComparison.Ordinal);
        Assert.Contains("Microsoft.EntityFrameworkCore", host.Logs.Text, StringComparison.Ordinal);
    }
}
