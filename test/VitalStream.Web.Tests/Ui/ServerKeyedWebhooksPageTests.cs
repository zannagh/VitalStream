// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The webhooks page for server-keyed accounts only: resuming and a new secret need the server's keys. They create
/// server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedWebhooksPageTests
{
    private const string Path = "/webhooks";

    [PostgresFact]
    public async Task PausePingNewSecretAndDelete_WorkFromThePage()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (id, old) = await WebhookFlows.CreatedAsync(browser, "sleep");

        await browser.SubmitAsync(Path, "act", ("Act", "ping:" + id));
        await browser.SubmitAsync(Path, "act", ("Act", "pause:" + id));
        Assert.Contains("Paused", (await browser.OpenAsync(Path)).Text, StringComparison.Ordinal);
        Assert.Contains("ping", (await browser.OpenAsync(Path + "?log=" + id)).Text, StringComparison.Ordinal);
        await browser.SubmitAsync(Path, "act", ("Act", "resume:" + id));
        Assert.Equal(WebhookState.Active, (await WebhookFlows.RowsAsync(host, userId, id)).Webhook.State);

        var panel = await browser.OpenAsync(Path + "?rotate=" + id);
        var rotated = await browser.SubmitAsync(Path + "?rotate=" + id, "rotate", ("Webhook", id.ToString()), ("Nonce", PageForms.Hidden(panel.Html, "Nonce")));
        Assert.NotEqual(old, PageForms.Secret(rotated.Html));

        await browser.SubmitAsync(Path + "?delete=" + id, "delete", ("Webhook", id.ToString()), ("Reason", "routine"));
        Assert.Empty((await WebhookFlows.ListedAsync(browser)).EnumerateArray());
    }
}
