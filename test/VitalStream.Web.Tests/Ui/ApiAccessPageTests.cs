// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Ui;

/// <summary>Making, listing, renewing and revoking API credentials through the page, with the checks of the JSON routes.</summary>
[Trait("Db", "Postgres")]
public sealed class ApiAccessPageTests
{
    private const string Path = "/api-access";

    [PostgresFact]
    public async Task Create_NeedsARecentPassphrase_AndShowsTheSecretOnceWithoutCaching()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await UnlockedAccountAsync(host);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        var refused = await Create(browser, "Nightly export", ["sleep"], 30);
        Assert.Contains("within the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());

        await browser.UnlockThroughPageAsync(passphrase, "/unlock?next=api-access");
        var page = await browser.OpenAsync(Path);
        using var response = await browser.PostFormAsync(Path, Fields(page.Html, "create", ("Name", "Nightly export"), ("Groups", "sleep"), ("Groups", "vitals"), ("Days", "30")));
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

        Assert.True(page.Status == HttpStatusCode.OK, $"{page.Status} {page.Location}");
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
    public async Task Create_WithoutTheAntiforgeryToken_IsRefused()
    {
        await using var host = IdentityHost.Start();
        var (_, browser, _) = await UnlockedAccountAsync(host);

        using var response = await browser.PostFormAsync(Path, [new("_handler", "create"), new("Name", "No token"), new("Groups", "vitals"), new("Days", "90")]);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await ListedAsync(browser)).EnumerateArray());
    }

    [PostgresFact]
    public async Task Revoke_AsksFirst_ThenStopsTheCredential_AndLeakedNeedsThePassphrase()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await UnlockedAccountAsync(host);
        var (first, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (second, other) = await CreatedAsync(browser, Body(read: ["vitals"]));

        var ask = await browser.OpenAsync(Path + "?revoke=" + first);
        Assert.Contains("Revoke <bdi>Synthetic consumer</bdi>?", ask.Html, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));

        var routine = await browser.SubmitAsync(Path + "?revoke=" + first, "revoke", ("Credential", first.ToString()), ("Reason", "routine"));
        Assert.Equal("api-access?done=revoked", routine.Location?.TrimStart('/'));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
        Assert.Contains("was revoked", (await browser.OpenAsync(Path + "?done=revoked")).Text, StringComparison.Ordinal);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var refused = await browser.SubmitAsync(Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Contains("within the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
        Assert.Null((await RowAsync(host, userId, second)).RevokedAt);

        await browser.UnlockThroughPageAsync(passphrase, "/unlock?next=api-access");
        var leaked = await browser.SubmitAsync(Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Equal("api-access?done=leaked", leaked.Location?.TrimStart('/'));
        Assert.True((await RowAsync(host, userId, second)).RevokedForCause);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, other));
    }

    [PostgresFact]
    public async Task Renew_MakesANewSecretWithTheSameGroups_AndLeavesTheOldOneUntilRevoked()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (oldId, oldSecret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"]));

        var renewed = await browser.SubmitAsync(Path, "renew", ("Credential", oldId.ToString()));

        var secret = PageForms.Secret(renewed.Html);
        Assert.NotEqual(oldSecret, secret);
        var rows = (await ListedAsync(browser)).EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        var newId = rows.Select(r => r.GetProperty("id").GetGuid()).Single(id => id != oldId);
        Assert.Equal((await RowAsync(host, userId, oldId)).Scopes, (await RowAsync(host, userId, newId)).Scopes);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, oldSecret));
    }

    [PostgresFact]
    public async Task OtherAccounts_CannotRenewOrConfirmRevokingACredential()
    {
        await using var host = IdentityHost.Start();
        var (userId, alice, _) = await UnlockedAccountAsync(host);
        var (_, bob, _) = await UnlockedAccountAsync(host);
        var (id, _) = await CreatedAsync(alice);

        var asked = await bob.OpenAsync(Path + "?revoke=" + id);
        var renewed = await bob.SubmitAsync(Path, "renew", ("Credential", id.ToString()));
        var revoked = await bob.SubmitAsync(Path + "?revoke=" + id, "revoke", ("Credential", id.ToString()), ("Reason", "routine"));

        Assert.DoesNotContain("Synthetic consumer", asked.Html, StringComparison.Ordinal);
        Assert.Empty((await ListedAsync(bob)).EnumerateArray());
        Assert.Contains("did not work", renewed.Text, StringComparison.Ordinal);
        Assert.NotEqual(HttpStatusCode.Redirect, revoked.Status);
        Assert.Null((await RowAsync(host, userId, id)).RevokedAt);
        Assert.Single((await ListedAsync(alice)).EnumerateArray());
    }

    private static Task<PageResult> Create(Browser browser, string name, string[] groups, int days) =>
        browser.SubmitAsync(Path, "create", [("Name", name), ("Days", days.ToString()), .. groups.Select(g => ("Groups", g))]);

    private static IEnumerable<KeyValuePair<string, string>> Fields(string html, string handler, params (string Name, string Value)[] fields) =>
        fields.Select(f => KeyValuePair.Create(f.Name, f.Value))
            .Append(KeyValuePair.Create("_handler", handler))
            .Append(KeyValuePair.Create(PageForms.TokenField, PageForms.Token(html)));
}
