// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Making, listing, replacing and revoking API credentials through the page, with the checks of the JSON routes.</summary>
[Trait("Db", "Postgres")]
public sealed class ApiAccessPageTests
{
    private const string Path = "/api-access";

    [PostgresFact]
    public async Task Create_NeedsAFreshPasskeySignIn_AndShowsTheSecretOnceWithoutCaching()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await UnlockedAccountAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        var refused = await Create(browser, "Nightly export", ["sleep"], 30);
        Assert.Contains("from the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        using var response = await SendAsync(browser, Path, (await browser.OpenAsync(Path)).Html, "create", [("Name", "Nightly export"), ("PublicKey", ReceiverKey.PublicText), ("Groups", "sleep"), ("Groups", "vitals"), ("Days", "30")]);
        var html = await response.Content.ReadAsStringAsync();
        var secret = PageForms.Secret(html);

        Assert.Contains("no-store", response.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
        Assert.Matches("^vs_[0-9a-f]{32}_[A-Za-z0-9_-]{43}$", secret);
        Assert.Equal(1, html.Split(secret).Length - 1);
        MarkupAssert.NothingInline(html);
        var row = (await ListedAsync(browser)).EnumerateArray().Single();
        Assert.Equal(new[] { "read:sleep", "read:vitals" }, row.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(host.Clock.GetUtcNow().AddDays(30).ToUnixTimeSeconds(), (await RowAsync(host, userId, row.GetProperty("id").GetGuid())).ExpiresAt.ToUnixTimeSeconds());

        var later = await browser.OpenAsync(Path);
        Assert.DoesNotContain(SecretText(secret), later.Html, StringComparison.Ordinal);
        Assert.Contains("Nightly export", later.Text, StringComparison.Ordinal);
        Assert.Contains("sleep, vitals", later.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task TheForm_OffersNoWriteScope_PreselectsNoGroup_AndDefaultsTo90Days()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        var page = await browser.OpenAsync(Path);

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.DoesNotContain("checked", page.Html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("write:", page.Html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"90\" selected", page.Html, StringComparison.Ordinal);
        Assert.Contains("name=\"Groups\" value=\"vitals\"", page.Html, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task Create_WithoutAGroupOrAName_MakesNothing()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        var noGroup = await Create(browser, "Nameless group", [], 90);
        var noName = await Create(browser, " ", ["vitals"], 90);

        Assert.Contains("Choose at least one", noGroup.Text, StringComparison.Ordinal);
        Assert.Contains("name", noName.Text, StringComparison.Ordinal);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task Create_WithoutAValidPublicKey_MakesNothing()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        foreach (var text in new[] { string.Empty, "not a key", Convert.ToBase64String(new byte[32]), ReceiverKey.PublicText + "AAAA" })
        {
            Assert.Contains("public key is not valid", (await Create(browser, "Script", ["sleep"], 30, ("PublicKey", text))).Text, StringComparison.Ordinal);
        }

        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task Create_WithoutTheAntiforgeryToken_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        using var response = await browser.PostFormAsync(Path, [new("_handler", "create"), new("Name", "No token"), new("Groups", "vitals"), new("Days", "90")]);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task Create_SentTwice_MakesOneCredential()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);
        var html = (await browser.OpenAsync(Path)).Html;
        (string, string)[] fields = [("Name", "Once only"), ("Groups", "sleep"), ("Days", "90")];

        using var first = await SendAsync(browser, Path, html, "create", fields);
        using var second = await SendAsync(browser, Path, html, "create", fields);

        Assert.Contains("class=\"secret\"", await first.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Contains("already used", WebUtility.HtmlDecode(await second.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Single((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task ReadingTheReproductiveGroup_NeedsAnExplicitConfirmation()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        var refused = await Create(browser, "Cycle report", ["reproductive"], 30);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
        var made = await Create(browser, "Cycle report", ["reproductive"], 30, ("ConfirmReproductive", "yes"));

        Assert.Contains("reproductive health data", refused.Text, StringComparison.Ordinal);
        Assert.Contains("class=\"secret\"", made.Html, StringComparison.Ordinal);
        Assert.Single((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresTheory]
    [InlineData("symptoms", "ConfirmSymptoms", "symptom data")]
    [InlineData("routes", "ConfirmRoutes", "workout routes")]
    [InlineData("location", "ConfirmLocation", "location points")]
    [InlineData("device", "ConfirmDevice", "device events")]
    public async Task ReadingTheSymptomsOrRoutesGroup_NeedsItsOwnConfirmation_NotTheReproductiveOne(string group, string field, string noun)
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        var refused = await Create(browser, "Report", [group], 30);
        var wrongTick = await Create(browser, "Report", [group], 30, ("ConfirmReproductive", "yes"));
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
        var made = await Create(browser, "Report", [group], 30, (field, "yes"));

        Assert.Contains(noun, refused.Text, StringComparison.Ordinal);
        Assert.Contains(noun, wrongTick.Text, StringComparison.Ordinal);
        Assert.Contains("class=\"secret\"", made.Html, StringComparison.Ordinal);
        Assert.Single((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task Revoke_AsksFirst_ThenStopsTheCredential_AndLeakedNeedsTheStepUp()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await UnlockedAccountAsync(host);
        var (first, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (second, other) = await CreatedAsync(browser, Body(read: ["vitals"]));

        var ask = await browser.OpenAsync(Path + "?revoke=" + first);
        Assert.Contains("Revoke <bdi>Synthetic consumer</bdi>?", ask.Html, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));

        var routine = await Post(browser, Path + "?revoke=" + first, "revoke", ("Credential", first.ToString()), ("Reason", "routine"));
        Assert.Equal("api-access?done=revoked", routine.Location?.TrimStart('/'));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
        Assert.Contains("was revoked", (await browser.OpenAsync(Path + "?done=revoked")).Text, StringComparison.Ordinal);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var refused = await Post(browser, Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Contains("from the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Null((await RowAsync(host, userId, second)).RevokedAt);

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        var leaked = await Post(browser, Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Equal("api-access?done=leaked", leaked.Location?.TrimStart('/'));
        Assert.True((await RowAsync(host, userId, second)).RevokedForCause);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, other));
    }

    [PostgresFact]
    public async Task Replace_MakesFreshKeysForTheSameGroups_AndRevokesTheOldOneInTheSameStep()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await UnlockedAccountAsync(host);
        var (oldId, oldSecret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"]));
        var url = Path + "?replace=" + oldId;
        Assert.Contains("Replace <bdi>Synthetic consumer</bdi>", (await browser.OpenAsync(url)).Text, StringComparison.Ordinal);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Contains("from the last 10 minutes", (await Post(browser, url, "replace", ("Credential", oldId.ToString()))).Text, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, oldSecret));

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        var replaced = await Post(browser, url, "replace", ("Credential", oldId.ToString()));

        var secret = PageForms.Secret(replaced.Html);
        var newId = (await ListedAsync(browser)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Single(id => id != oldId);
        Assert.Equal((await RowAsync(host, userId, oldId)).Scopes, (await RowAsync(host, userId, newId)).Scopes);
        Assert.Equal(["sleep", "vitals"], await ReadableGroupsAsync(host, userId, newId));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, oldSecret));
        Assert.NotNull((await RowAsync(host, userId, oldId)).RevokedAt);
    }

    [PostgresFact]
    public async Task Replace_RefusesRevokedTamperedAndWritingCredentials()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (revoked, _) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (tampered, tamperedSecret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (writer, _) = await CreatedAsync(browser, Body(read: ["sleep"], writes: ["vitals"]));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, revoked)).StatusCode);
        await using (var context = host.Contexts.For(userId))
        {
            await context.ApiCredentials.Where(c => c.Id == tampered)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Scopes, new[] { "read:sleep", "read:reproductive" }));
        }

        foreach (var id in new[] { revoked, tampered, writer })
        {
            var page = await browser.OpenAsync(Path + "?replace=" + id);
            Assert.DoesNotContain("id=\"replace-title\"", page.Html, StringComparison.Ordinal);
            var posted = await Post(browser, Path + "?replace=" + id, "replace", ("Credential", id.ToString()));
            Assert.DoesNotContain("class=\"secret\"", posted.Html, StringComparison.Ordinal);
        }

        Assert.Contains("Failed an integrity check", (await browser.OpenAsync(Path)).Text, StringComparison.Ordinal);
        Assert.Equal(3, (await ListedAsync(browser)).GetArrayLength());
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, tamperedSecret));
    }

    [PostgresFact]
    public async Task OtherAccounts_CannotReplaceOrConfirmRevokingACredential()
    {
        await using var host = IdentityHost.Start();
        var (userId, alice, _) = await UnlockedAccountAsync(host);
        var (_, bob, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(alice);

        var asked = await bob.OpenAsync(Path + "?revoke=" + id);
        var replaced = await Post(bob, Path + "?replace=" + id, "replace", ("Credential", id.ToString()));
        var revoked = await Post(bob, Path + "?revoke=" + id, "revoke", ("Credential", id.ToString()), ("Reason", "routine"));

        Assert.DoesNotContain("Synthetic consumer", asked.Html, StringComparison.Ordinal);
        Assert.Empty((await ListedAsync(bob)).EnumerateArray());
        Assert.NotEqual(HttpStatusCode.Redirect, revoked.Status);
        Assert.DoesNotContain("class=\"secret\"", replaced.Html, StringComparison.Ordinal);
        Assert.Null((await RowAsync(host, userId, id)).RevokedAt);
        Assert.Single((await ListedAsync(alice)).EnumerateArray());
    }

    private static Task<PageResult> Create(Browser browser, string name, string[] groups, int days, params (string, string)[] more) =>
        Post(browser, Path, "create", [("Name", name), ("Days", days.ToString()), .. groups.Select(g => ("Groups", g)), .. more]);

    private static async Task<PageResult> Post(Browser browser, string url, string handler, params (string Name, string Value)[] fields)
    {
        var page = await browser.OpenAsync(url);
        using var response = await SendAsync(browser, url, page.Html, handler, fields);
        var location = response.Headers.Location is { } target ? (target.IsAbsoluteUri ? target.PathAndQuery : target.OriginalString) : null;
        return new PageResult(response.StatusCode, location, await response.Content.ReadAsStringAsync());
    }

    // The form as a browser sends it: the page's antiforgery token and one-time number, and the fields typed.
    private static Task<HttpResponseMessage> SendAsync(Browser browser, string url, string html, string handler, (string Name, string Value)[] fields) =>
        browser.PostFormAsync(url, fields.Where(f => f.Name != "PublicKey").Select(f => KeyValuePair.Create(f.Name, f.Value))
            .Append(KeyValuePair.Create("PublicKey", fields.Where(f => f.Name == "PublicKey").Select(f => f.Value).FirstOrDefault(ReceiverKey.PublicText)))
            .Append(KeyValuePair.Create("_handler", handler))
            .Append(KeyValuePair.Create(PageForms.TokenField, PageForms.Token(html)))
            .Append(KeyValuePair.Create("Nonce", PageForms.Hidden(html, "Nonce"))));
}
