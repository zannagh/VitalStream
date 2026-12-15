// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Ui;

/// <summary>
/// The API access page for server-keyed accounts only: replacing a credential makes new group keys for it, and a leaked
/// revocation rotates them. They create server-keyed accounts and go with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedApiAccessPageTests
{
    private const string Path = "/api-access";

    [PostgresFact]
    public async Task Revoke_AsksFirst_ThenStopsTheCredential_AndLeakedNeedsTheStepUp()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (first, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        var (second, other) = await CreatedAsync(browser, Body(read: ["vitals"]));

        var ask = await browser.OpenAsync(Path + "?revoke=" + first);
        Assert.Contains("Revoke <bdi>Synthetic consumer</bdi>?", ask.Html, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));

        var routine = await ApiAccessPageTests.Post(browser, Path + "?revoke=" + first, "revoke", ("Credential", first.ToString()), ("Reason", "routine"));
        Assert.Equal("api-access?done=revoked", routine.Location?.TrimStart('/'));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
        Assert.Contains("was revoked", (await browser.OpenAsync(Path + "?done=revoked")).Text, StringComparison.Ordinal);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        var refused = await ApiAccessPageTests.Post(browser, Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Contains("from the last 10 minutes", refused.Text, StringComparison.Ordinal);
        Assert.Null((await RowAsync(host, userId, second)).RevokedAt);

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        var leaked = await ApiAccessPageTests.Post(browser, Path + "?revoke=" + second, "revoke", ("Credential", second.ToString()), ("Reason", "leaked"));
        Assert.Equal("api-access?done=leaked", leaked.Location?.TrimStart('/'));
        Assert.True((await RowAsync(host, userId, second)).RevokedForCause);
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, other));
    }

    [PostgresFact]
    public async Task Replace_MakesFreshKeysForTheSameGroups_AndRevokesTheOldOneInTheSameStep()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase) = await AccountSetupFlows.UnlockedAccountAsync(host);
        var (oldId, oldSecret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"]));
        var url = Path + "?replace=" + oldId;
        Assert.Contains("Replace <bdi>Synthetic consumer</bdi>", (await browser.OpenAsync(url)).Text, StringComparison.Ordinal);

        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Contains("from the last 10 minutes", (await ApiAccessPageTests.Post(browser, url, "replace", ("Credential", oldId.ToString()))).Text, StringComparison.Ordinal);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, oldSecret));

        browser = await IdentityFlows.SignedInAsync(host, userId);
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        var replaced = await ApiAccessPageTests.Post(browser, url, "replace", ("Credential", oldId.ToString()));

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
        var (userId, browser, _) = await AccountSetupFlows.UnlockedAccountAsync(host);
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
            var posted = await ApiAccessPageTests.Post(browser, Path + "?replace=" + id, "replace", ("Credential", id.ToString()));
            Assert.DoesNotContain("class=\"secret\"", posted.Html, StringComparison.Ordinal);
        }

        Assert.Contains("Failed an integrity check", (await browser.OpenAsync(Path)).Text, StringComparison.Ordinal);
        Assert.Equal(3, (await ListedAsync(browser)).GetArrayLength());
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, tamperedSecret));
    }
}
