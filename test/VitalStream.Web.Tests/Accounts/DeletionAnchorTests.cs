// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Push;
using VitalStream.Web.Tests.Ui;
using static VitalStream.Web.Tests.Accounts.NoticeTests;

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
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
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
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await SetColumnAsync(host, userId, host.Clock.GetUtcNow());

        Assert.DoesNotContain("will be deleted after", (await browser.OpenAsync("/")).Text, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, (await FeedAsync(browser)).GetProperty("deletionDueAt").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
    }

    [PostgresFact]
    public async Task Request_WakesThePhones_WhichSeeTheNoticeAndTheDueTime()
    {
        var fake = new FakePushSender();
        await using var host = PushHintTests.StartWith(fake);
        var (_, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        using (var put = await phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = new string('a', 64) }))
        {
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        }

        var due = await DeletionRequestTests.RequestAsync(browser);

        Assert.True(await fake.NextAsync(TimeSpan.FromSeconds(10)));
        using var notices = await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices");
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

    [PostgresFact]
    public async Task DeletePage_IdentifiesTheSignedInAccount_WithItsNameEncoded()
    {
        await using var host = IdentityHost.Start();
        await IdentityFlows.SeedAccountAsync(host.Contexts, isOwner: true);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, "Pat <member> & Co."));
        }

        using var member = await IdentityFlows.SignedInAsync(host, userId);

        var page = await member.OpenAsync("/security/delete");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("This request will delete the signed-in account <strong>Pat &lt;member&gt; &amp; Co.</strong>.", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Pat <member>", page.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic Owner", page.Html, StringComparison.Ordinal);
    }

    private static async Task SetColumnAsync(IdentityHost host, Guid userId, DateTimeOffset? value)
    {
        await using var context = host.Contexts.For(userId);
        await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DeleteDueAt, value));
    }
}
