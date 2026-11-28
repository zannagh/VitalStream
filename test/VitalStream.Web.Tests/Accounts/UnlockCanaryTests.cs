// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.UnlockTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Runs unlock, wrong and right, with all log levels on; no passphrase reaches a log line, a span or a response.</summary>
[Trait("Db", "Postgres")]
public sealed class UnlockCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task Unlock_LeavesNoPassphraseInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        var (_, browser) = await AccountWithKeysAsync(host);
        var responses = new StringBuilder();
        foreach (var passphrase in new[] { Marker, "vq8 Lantern-orbit 3 fizzled ##mauve", Marker + "\n" })
        {
            responses.Append(await (await UnlockAsync(browser, passphrase)).Content.ReadAsStringAsync());
            responses.Append(await (await browser.GetAsync("/account/unlock")).Content.ReadAsStringAsync());
        }

        await browser.PostAsync("/account/lock");
        await host.Factory.DisposeAsync();

        foreach (var secret in new[] { Marker, "Lantern-orbit" })
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced at all.
        Assert.Contains("/account/unlock", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/lock", host.Spans.Text, StringComparison.Ordinal);
    }
}
