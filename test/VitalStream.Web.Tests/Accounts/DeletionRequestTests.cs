// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.NoticeTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Asking for and cancelling the account deletion: who may do either, the notices, and the request as the manifest
/// anchor records it (outside Postgres), which alone makes a deletion count.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class DeletionRequestTests
{
    [PostgresFact]
    public async Task Request_NeedsTheWordAndARecentSignIn_AndAFreshPasskeyCancels()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/deletion", new { confirm = "Delete" })).StatusCode);
        var requests = await Task.WhenAll(RequestAsync(browser), RequestAsync(other));
        var due = requests[0];

        Assert.Equal((host.Clock.GetUtcNow() + AccountDeletion.Delay).ToUnixTimeMilliseconds(), due.ToUnixTimeMilliseconds());
        Assert.Equal(due, requests[1]);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeletionRequested"));
        Assert.Equal(due, (await FeedAsync(browser)).GetProperty("deletionDueAt").GetDateTimeOffset());
        Assert.True(Anchors(host).IsDeleteDue(userId, host.Clock.GetUtcNow() + AccountDeletion.Delay, AccountDeletion.Delay));

        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync("/account/deletion")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/account/deletion")).StatusCode);
        var view = await (await browser.GetAsync("/account/deletion")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("dueAt").ValueKind);
        Assert.Equal(["DeletionCancelled", "DeletionRequested", "DeviceEnrolled"], (await NoticeKindsAsync(browser)).Order());
        Assert.False(Anchors(host).HasDeleteRequest(userId));

        // Later: the sign-in is old, and only a new one allows asking.
        host.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/deletion", new { confirm = "delete" })).StatusCode);
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        await RequestAsync(fresh);
    }

    [PostgresFact]
    public async Task PhoneKeyedAccount_AFreshAppleSessionCannotCancel_AFreshPasskeyStillCan()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        using var passkey = await IdentityFlows.SignedInAsync(host, userId);
        await RequestAsync(browser);

        Assert.Equal(HttpStatusCode.Forbidden, (await apple.DeleteAsync("/account/deletion")).StatusCode);
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        Assert.Equal(HttpStatusCode.NoContent, (await passkey.DeleteAsync("/account/deletion")).StatusCode);
        Assert.False(Anchors(host).HasDeleteRequest(userId));
    }

    [PostgresFact]
    public async Task PhoneKeyedAccountAwaitingItsPhone_AFreshAppleSessionCannotCancel_AFreshPasskeyStillCan()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await PhoneSetupFlows.SeededAsync(host);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        using var passkey = await IdentityFlows.SignedInAsync(host, userId);
        await RequestAsync(browser);

        Assert.Equal(HttpStatusCode.Forbidden, (await apple.DeleteAsync("/account/deletion")).StatusCode);
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        Assert.Equal(HttpStatusCode.NoContent, (await passkey.DeleteAsync("/account/deletion")).StatusCode);
        Assert.False(Anchors(host).HasDeleteRequest(userId));
    }

    [PostgresFact]
    public async Task AccountWithoutKeys_AsksWithAFreshSignIn_ButOnlyAFreshPasskeyCancels()
    {
        await using var host = IdentityHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        using var browser = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);
        using var passkey = await IdentityFlows.SignedInAsync(host, userId);

        await RequestAsync(browser);
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.DeleteAsync("/account/deletion")).StatusCode);
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        Assert.Equal(HttpStatusCode.NoContent, (await passkey.DeleteAsync("/account/deletion")).StatusCode);
        Assert.False(Anchors(host).HasDeleteRequest(userId));
    }

    [PostgresFact]
    public async Task DueTimeSetOnlyInTheDatabase_IsNotARequest_AndAskingRecordsARealOne()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        var planted = host.Clock.GetUtcNow() - TimeSpan.FromDays(30);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.DeleteDueAt, planted));
        }

        Assert.False(Anchors(host).HasDeleteRequest(userId));
        Assert.False(Anchors(host).IsDeleteDue(userId, host.Clock.GetUtcNow(), AccountDeletion.Delay));

        var due = await RequestAsync(browser);
        Assert.True(due > host.Clock.GetUtcNow());
        Assert.True(Anchors(host).HasDeleteRequest(userId));
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "DeletionRequested"));
    }

    [PostgresFact]
    public async Task Phone_CancelsTheDeletion_AndTheLastPhoneIsKeptAsCanceller()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await RequestAsync(browser);

        // The only phone asks to be unpaired: it is kept, held back, and may do nothing but cancel.
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);
        var grants = host.Factory.Services.GetRequiredService<DeviceGrants>();
        Assert.True(grants.IsUnpairPending(phone.DeviceId, userId));
        Assert.Equal(HttpStatusCode.Forbidden, (await phone.SendAsync(HttpMethod.Get, "/sync/v1/notices")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/deletion")).StatusCode);

        // Cancelling ended the request, so the held-back unpairing is completed (as every path ending a request does).
        Assert.Null((await UserAsync(host, userId)).DeleteDueAt);
        Assert.NotNull((await CredentialRotationTests.DeviceAsync(host, userId, phone.DeviceId)).RevokedAt);
        Assert.False(grants.IsUnpairPending(phone.DeviceId, userId));
        await using var context = host.Contexts.For(userId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionCancelled));
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeviceUnpaired && n.DeviceId == phone.DeviceId));
    }

    [PostgresFact]
    public async Task HeldBackPhone_IsRefused_OnceTheDeletionRequestIsGoneFromTheAnchor()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await RequestAsync(browser);
        Assert.Equal(HttpStatusCode.Conflict, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/device")).StatusCode);

        // Someone clears the request outside the server's paths: the phone may no longer even cancel.
        Anchors(host).CancelDelete(userId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.SendAsync(HttpMethod.Delete, "/sync/v1/deletion")).StatusCode);
    }

    [PostgresFact]
    public async Task RequestIntentWhoseCommitFailed_IsDropped_AndOneThatCommittedIsConfirmed()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, _, _) = await PhoneSetupFlows.ReadyAsync(host);
        var anchors = Anchors(host);
        var at = DateTimeOffset.FromUnixTimeMilliseconds(host.Clock.GetUtcNow().ToUnixTimeMilliseconds());

        anchors.IntendDeleteRequest(userId, at);
        anchors.ReconcileDeleteRequest(userId, null, AccountDeletion.Delay, at + ManifestAnchors.IntentSettle - TimeSpan.FromSeconds(1));
        Assert.True(anchors.HasDeleteRequest(userId));
        anchors.ReconcileDeleteRequest(userId, null, AccountDeletion.Delay, at + ManifestAnchors.IntentSettle);
        Assert.False(anchors.HasDeleteRequest(userId));

        anchors.IntendDeleteRequest(userId, at);
        anchors.ReconcileDeleteRequest(userId, at + AccountDeletion.Delay, AccountDeletion.Delay, at + ManifestAnchors.IntentSettle);
        Assert.True(anchors.IsDeleteDue(userId, at + AccountDeletion.Delay, AccountDeletion.Delay));
        Assert.False(anchors.IsDeleteDue(userId, at + AccountDeletion.Delay - TimeSpan.FromSeconds(1), AccountDeletion.Delay));
    }

    internal static async Task<DateTimeOffset> RequestAsync(Browser browser)
    {
        using var answer = await browser.PostAsync("/account/deletion", new { confirm = "delete" });
        Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("dueAt").GetDateTimeOffset();
    }

    private static ManifestAnchors Anchors(IdentityHost host) => host.Factory.Services.GetRequiredService<ManifestAnchors>();

    private static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }
}
