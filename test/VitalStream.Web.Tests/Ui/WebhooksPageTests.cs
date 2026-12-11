// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Webhooks through the page, with the checks of the JSON routes.</summary>
[Trait("Db", "Postgres")]
public sealed class WebhooksPageTests
{
    private const string Path = "/webhooks";

    [PostgresFact]
    public async Task Create_NeedsAFreshPasskeySignIn_AndShowsTheSecretOnce()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await CredentialFlows.UnlockedAccountAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var refused = await CreateAsync(browser, ["sleep"]);
        Assert.Contains("from the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Empty((await WebhookFlows.ListedAsync(browser)).EnumerateArray());

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        var made = await CreateAsync(browser, ["sleep", "vitals"]);

        var secret = PageForms.Secret(made.Html);
        Assert.Matches("^vsw_[0-9a-f]{32}_[A-Za-z0-9_-]{43}$", secret);
        MarkupAssert.NothingInline(made.Html);
        var later = await browser.OpenAsync(Path);
        Assert.DoesNotContain(secret, later.Html, StringComparison.Ordinal);
        Assert.Contains("vitals, sleep", later.Text, StringComparison.Ordinal);
        Assert.Contains("Active", later.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task EveryRestrictedGroup_NeedsItsOwnTick()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        foreach (var group in new[] { "reproductive", "symptoms", "routes", "location", "device" }.Where(g => TypeGroupNames.TryParse(g, out _)))
        {
            var refused = await CreateAsync(browser, [group]);
            Assert.Contains("Confirm that the webhook may send", refused.Text, StringComparison.Ordinal);
            var made = await CreateAsync(browser, [group], ("Confirm-" + group, "yes"));
            Assert.Contains("class=\"secret\"", made.Html, StringComparison.Ordinal);
        }
    }

    [PostgresFact]
    public async Task AFormSentTwice_MakesOneWebhook()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
        var nonce = PageForms.Hidden((await browser.OpenAsync(Path)).Html, "Nonce");
        (string, string)[] fields = [("Name", "Hook"), ("Url", WebhookFlows.Url), ("PublicKey", ReceiverKey.PublicText), ("Groups", "sleep"), ("Days", "0"), ("Nonce", nonce)];

        await browser.SubmitAsync(Path, "create", fields);
        var second = await browser.SubmitAsync(Path, "create", fields);

        Assert.Contains("already used", second.Text, StringComparison.Ordinal);
        Assert.Single((await WebhookFlows.ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task PausePingNewSecretAndDelete_WorkFromThePage()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(host);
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

    [PostgresFact]
    public async Task AResend_FromTheLog_IsQueued()
    {
        await using var stage = await WebhookStage.StartAsync();
        var (id, _) = await WebhookFlows.CreatedAsync(stage.Browser, "activity");
        await stage.UploadAsync(1);
        await stage.RunAsync();
        var first = Assert.Single(await stage.LogAsync());

        var sent = await stage.Browser.SubmitAsync(Path + "?log=" + id, "redeliver", ("Delivery", first.Id.ToString()));

        Assert.Equal(HttpStatusCode.Redirect, sent.Status);
        Assert.Equal(1, await stage.RunAsync());
        Assert.Equal(2, stage.Sender.Messages.Count);
    }

    private static async Task<PageResult> CreateAsync(Browser browser, string[] groups, params (string, string)[] more)
    {
        var page = await browser.OpenAsync(Path);
        return await browser.SubmitAsync(
            Path, "create", [("Name", "Hook"), ("Url", WebhookFlows.Url), ("PublicKey", ReceiverKey.PublicText), ("Days", "0"), ("Nonce", PageForms.Hidden(page.Html, "Nonce")), .. groups.Select(g => ("Groups", g)), .. more]);
    }
}
