// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Push;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Whether a deletion is pending is the manifest anchor's to say: <c>users.delete_due_at</c> is for display only, so
/// clearing or setting it in the database changes no page, feed or hold-back. A new request reaches the phones.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeletionAnchorTests
{
    [PostgresFact]
    public async Task ColumnCleared_BannerFeedAndLastPhoneHoldBack_StillFollowTheAnchor()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        var due = await DeletionRequestTests.RequestAsync(browser);
        await SetColumnAsync(host, userId, null);

        Assert.Contains("will be deleted after", (await browser.OpenAsync("/")).Text, StringComparison.Ordinal);
        Assert.Equal(due, (await FeedAsync(browser)).GetProperty("deletionDueAt").GetDateTimeOffset());
        var view = await (await browser.GetAsync("/account/deletion")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(due, view.GetProperty("dueAt").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
    }

    [PostgresFact]
    public async Task ColumnSetWithoutARequest_ShowsNothing_AndHoldsNoPhoneBack()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await CredentialRotationTests.PairedAsync(host);
        await SetColumnAsync(host, userId, host.Clock.GetUtcNow());

        Assert.DoesNotContain("will be deleted after", (await browser.OpenAsync("/")).Text, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, (await FeedAsync(browser)).GetProperty("deletionDueAt").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
    }

    [PostgresFact]
    public async Task IdentityKeyColumnCleared_DoesNotLetASignedInSessionCancel()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await SetUpAccountAsync(host);
        await DeletionRequestTests.RequestAsync(browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.IdentityPublicKey, (byte[]?)null));
        }

        using var fresh = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        Assert.Equal(HttpStatusCode.Forbidden, (await fresh.DeleteAsync("/account/deletion")).StatusCode);
        Assert.Equal(JsonValueKind.String, (await FeedAsync(fresh)).GetProperty("deletionDueAt").ValueKind);
    }

    [PostgresFact]
    public async Task Request_WakesThePhones_WhichSeeTheNoticeAndTheDueTime()
    {
        var fake = new FakePushSender();
        await using var host = PushHintTests.StartWith(fake);
        await using var flows = await Writes.WriteFlows.StartAsync(host);
        using (var put = await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = new string('a', 64) }))
        {
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        }

        var due = await DeletionRequestTests.RequestAsync(flows.Browser);

        Assert.True(await fake.NextAsync(TimeSpan.FromSeconds(10)));
        using var notices = await flows.Phone.SendAsync(HttpMethod.Get, "/sync/v1/notices");
        var feed = await notices.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(due, feed.GetProperty("deletionDueAt").GetDateTimeOffset());
        Assert.Contains(feed.GetProperty("notices").EnumerateArray(), n => n.GetProperty("kind").GetString() == "DeletionRequested");
    }

    [PostgresFact]
    public async Task DeletePage_TellsTheOwnerThatTheServerBecomesOwnerless()
    {
        await using var host = IdentityHost.Start();
        using var owner = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true));
        using var member = await IdentityFlows.SignedInAsync(host, await IdentityFlows.SeedAccountAsync(host.Contexts));

        Assert.Contains("opens its setup again at its next start", (await owner.OpenAsync("/security/delete")).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("opens its setup again", (await member.OpenAsync("/security/delete")).Text, StringComparison.Ordinal);
    }

    private static async Task SetColumnAsync(IdentityHost host, Guid userId, DateTimeOffset? value)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DeleteDueAt, value));
    }
}
