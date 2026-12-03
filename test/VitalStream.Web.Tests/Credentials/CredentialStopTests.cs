// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Ui;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// A full key replacement or recovery stops every credential and drops its key material: the old root key and a copy of
/// the database must not open any new-epoch key through a credential's access key.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class CredentialStopTests
{
    [PostgresFact]
    public async Task FullRotation_StopsEveryCredential_DropsItsKeys_AndNamesEachInANotice()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (first, firstSecret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"], name: "First script"));
        var (second, secondSecret) = await CreatedAsync(browser, Body(read: ["sleep"], name: "Second script"));
        var (revoked, _) = await CreatedAsync(browser, Body(read: ["sleep"], name: "Gone script"));
        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(browser, revoked)).StatusCode);

        await RotateAsync(browser);

        foreach (var (id, secret) in new[] { (first, firstSecret), (second, secondSecret) })
        {
            var row = await RowAsync(host, userId, id);
            Assert.Null(row.SealedAccessKey);
            Assert.Null(row.AccessWrapCiphertext);
            Assert.Null(row.AccessWrapNonce);
            Assert.Empty(await WrapsAsync(host, userId, id));
            Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
            Assert.True(ListedStale(await ListedAsync(browser), id));
        }

        var notices = await NoticesAsync(browser);
        Assert.Equal(new Guid?[] { first, second }.Order().ToList(), notices.Where(n => n.Kind == "CredentialStopped").Select(n => n.Credential).Order().ToList());
        Assert.DoesNotContain("CredentialsStale", notices.Select(n => n.Kind));
    }

    [PostgresFact]
    public async Task Recovery_StopsCredentials_Too()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, code) = await SetUpAccountAsync(host);
        await UnlockTests.UnlockAsync(browser, passphrase);
        var (id, secret) = await CreatedAsync(browser, Body(read: ["sleep"]));
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);

        var newCode = await StartAsync(fresh, "/account/recover", new { recoveryCode = code, passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await fresh.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(newCode) })).StatusCode);

        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, secret));
        Assert.Null((await RowAsync(host, userId, id)).SealedAccessKey);
        Assert.Empty(await WrapsAsync(host, userId, id));
        Assert.Contains("CredentialStopped", await NoticeKindsAsync(fresh));
    }

    [PostgresFact]
    public async Task AStoppedCredential_ShowsAsStopped_AndIsReplacedWithFreshKeysAfterConfirmation()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, oldSecret) = await CreatedAsync(browser, Body(read: ["sleep", "vitals"], name: "Nightly export"));
        await RotateAsync(browser);
        await browser.UnlockThroughPageAsync(NewPassphrase, "/unlock?next=api-access");

        var listed = await browser.OpenAsync("/api-access");
        Assert.Contains("Stopped: the keys were replaced", listed.Text, StringComparison.Ordinal);
        Assert.Contains("Create a replacement", listed.Text, StringComparison.Ordinal);
        var panel = await browser.OpenAsync("/api-access?replace=" + id);
        Assert.Contains("sleep, vitals", panel.Text, StringComparison.Ordinal);
        var replaced = await browser.SubmitAsync("/api-access?replace=" + id, "replace", ("Credential", id.ToString()), ("PublicKey", ReceiverKey.PublicText), ("Nonce", PageForms.Hidden(panel.Html, "Nonce")));

        var secret = PageForms.Secret(replaced.Html);
        var newId = (await ListedAsync(browser)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Single(g => g != id);
        Assert.Equal(CredentialAuthOutcome.Accepted, await AuthenticateAsync(host, secret));
        Assert.Equal(["sleep", "vitals"], await ReadableGroupsAsync(host, userId, newId));
        Assert.Equal(CredentialAuthOutcome.Refused, await AuthenticateAsync(host, oldSecret));
        Assert.NotNull((await RowAsync(host, userId, id)).RevokedAt);
        Assert.NotEqual(oldSecret, secret);
    }

    private static async Task RotateAsync(Browser browser)
    {
        var code = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(code) })).StatusCode);
    }

    private static bool ListedStale(JsonElement list, Guid id) =>
        list.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id).GetProperty("stale").GetBoolean();

    private static async Task<List<(string Kind, Guid? Credential)>> NoticesAsync(Browser browser) =>
        [.. (await FeedAsync(browser)).GetProperty("notices").EnumerateArray().Select(n => (
            n.GetProperty("kind").GetString()!,
            n.TryGetProperty("credential", out var c) && c.ValueKind == JsonValueKind.Object ? c.GetProperty("id").GetGuid() : (Guid?)null))];
}
