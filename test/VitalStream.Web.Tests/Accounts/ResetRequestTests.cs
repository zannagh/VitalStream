// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.NoticeTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>Asking for, cancelling and carrying out a reset of an account made by phone setup.</summary>
[Trait("Db", "Postgres")]
public sealed class ResetRequestTests
{
    [PostgresFact]
    public async Task Reset_NeedsTheWordAndAFreshSignIn_AndOnlyAFreshPasskeyCanCancelIt()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PhoneSetupFlows.PairedAsync(host);
        using var other = await IdentityFlows.SignedInAsync(host, userId);
        using var apple = await IdentityFlows.SignedInAsync(host, userId, SignInMethod.Apple);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/account/reset", new { confirm = "Erase" })).StatusCode);
        var requests = await Task.WhenAll(RequestAsync(browser), RequestAsync(other));
        var due = requests[0];

        // Postgres keeps microseconds, the test clock has ticks.
        Assert.Equal((host.Clock.GetUtcNow() + AccountReset.Delay).ToUnixTimeMilliseconds(), due.ToUnixTimeMilliseconds());
        Assert.Equal(due, requests[1]);
        Assert.Single((await NoticeKindsAsync(browser)).Where(k => k == "ResetRequested"));
        Assert.Equal(due, (await FeedAsync(browser)).GetProperty("resetDueAt").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.Forbidden, (await apple.DeleteAsync("/account/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await other.DeleteAsync("/account/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync("/account/reset")).StatusCode);
        var view = await (await browser.GetAsync("/account/reset")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, view.GetProperty("dueAt").ValueKind);
        Assert.Equal(["ResetCancelled", "ResetRequested"], (await NoticeKindsAsync(browser)).Where(k => k.StartsWith("Reset", StringComparison.Ordinal)).Order());

        host.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/account/reset", new { confirm = "erase" })).StatusCode);
    }

    [PostgresFact]
    public async Task DueReset_WipesTheAccountsData_LeavesAnotherAccountsAlone_AndKeepsTheSignIn()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PhoneSetupFlows.PairedAsync(host);
        var (otherId, _, _) = await PhoneSetupFlows.PairedAsync(host);
        await SyntheticData.AddAsync(host.Contexts, userId, Guid.NewGuid());
        await SyntheticData.AddAsync(host.Contexts, otherId, Guid.NewGuid());
        await using (var flag = host.Contexts.For(userId))
        {
            await flag.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.ContextDataEnabled, true));
        }

        var others = await RowCountAsync(host, otherId);
        await RequestAsync(browser);

        host.Clock.Advance(AccountReset.Delay - TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        Assert.NotNull((await UserAsync(host, userId)).PhonePin);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await RunWorkerAsync(host);
        await RunWorkerAsync(host);

        var wiped = await UserAsync(host, userId);
        Assert.Null(wiped.PhonePin);
        Assert.Null(wiped.ResetDueAt);
        Assert.False(wiped.ContextDataEnabled);
        Assert.Equal(0, await RowCountAsync(host, userId));
        Assert.True(others > 0);
        Assert.Equal(others, await RowCountAsync(host, otherId));
        Assert.NotNull((await UserAsync(host, otherId)).PhonePin);

        // The account and its sign-in stay.
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        Assert.Equal(HttpStatusCode.OK, (await fresh.GetAsync("/auth/me")).StatusCode);
        Assert.Single((await NoticeKindsAsync(fresh)).Where(k => k == "ResetDone"));
    }

    [PostgresFact]
    public async Task CancelledReset_IsNotCarriedOut()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await PhoneSetupFlows.PairedAsync(host);
        await RequestAsync(browser);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/reset")).StatusCode);

        host.Clock.Advance(AccountReset.Delay);
        await RunWorkerAsync(host);

        var user = await UserAsync(host, userId);
        Assert.NotNull(user.PhonePin);
        Assert.Null(user.ResetDueAt);
        Assert.Equal(AccountState.Ready, user.AccountState);
        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        Assert.DoesNotContain("ResetDone", await NoticeKindsAsync(fresh));
    }

    [PostgresFact]
    public async Task ResetOfAnAccountWithServerAuthority_SendsItBackToAwaitingItsPhone_ButGivesItNoSetupCode()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, phone) = await PhoneSetupFlows.PairedAsync(host);
        await RequestAsync(browser);
        await using (var context = host.Contexts.For(userId))
        {
            await context.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.KeyAuthority, KeyAuthority.Server));
        }

        host.Clock.Advance(AccountReset.Delay);
        await RunWorkerAsync(host);

        var user = await UserAsync(host, userId);
        Assert.Equal(AccountState.AwaitingPhone, user.AccountState);
        Assert.Null(user.PhonePin);
        await using (var context = host.Contexts.For(userId))
        {
            Assert.Equal(0, await context.Devices.CountAsync(d => d.RevokedAt == null));
        }

        // Setup takes only an account whose row says its phone holds the keys, and the anchor records no opt-in for this
        // one, so flipping its row to phone keys later finds none either: it stays without keys.
        Assert.False(host.Factory.Services.GetRequiredService<ManifestAnchors>().HoldsPhoneOptInWithoutManifest(userId));
        using var signedIn = await IdentityFlows.SignedInAsync(host, userId);
        using var qr = await signedIn.PostAsync("/account/setup/qr");
        Assert.Equal(HttpStatusCode.Conflict, qr.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync(PhoneAccounts.ManifestRead)).StatusCode);
    }

    private static async Task<DateTimeOffset> RequestAsync(Browser browser)
    {
        using var answer = await browser.PostAsync("/account/reset", new { confirm = "erase" });
        Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("dueAt").GetDateTimeOffset();
    }

    private static Task RunWorkerAsync(IdentityHost host) =>
        host.Factory.Services.GetServices<IHostedService>().OfType<ResetWorker>().Single().RunOnceAsync(CancellationToken.None);

    private static async Task<User> UserAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        return await context.Users.AsNoTracking().SingleAsync();
    }

    // Rows a reset clears: samples, data keys, batches, queued writes, pending deletes, credentials and pairing codes.
    private static async Task<int> RowCountAsync(IdentityHost host, Guid userId)
    {
        await using var context = host.Contexts.For(userId);
        int[] counts =
        [
            await context.Samples.CountAsync(), await context.DataKeys.CountAsync(), await context.UploadBatches.CountAsync(),
            await context.WriteQueue.CountAsync(), await context.PendingDeletes.CountAsync(), await context.ApiCredentials.CountAsync(),
            await context.OneTimeTokens.CountAsync(t => t.Purpose == TokenPurpose.Pairing),
        ];
        return counts.Sum();
    }
}
