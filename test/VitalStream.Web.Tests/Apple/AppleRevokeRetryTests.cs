// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>
/// The Apple revocation of a deleted account: made before the deletion's transaction, retried with growing pauses for
/// up to seven days when Apple refuses, also for a deletion only found committed later; and events without an event
/// time deduped on their payload alone.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AppleRevokeRetryTests
{
    [PostgresFact]
    public async Task Revocation_RunsBeforeTheDeletionLocksTheAccountRow()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        await DeletionRequestTests.RequestAsync(browser);
        var rowFree = false;
        apple.Apple.OnRevoke = async () =>
        {
            await using var probe = apple.Host.Database.CreateContextWithoutRetries(null);
            await using var transaction = await probe.Database.BeginTransactionAsync();
            await probe.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {userId} FOR UPDATE NOWAIT").ToListAsync();
            rowFree = true;
        };

        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);

        Assert.True(rowFree);
        Assert.Single(apple.Apple.RevokeRequests);
    }

    [PostgresFact]
    public async Task RefusedRevocation_IsRetriedWithPauses_UntilAppleAcceptsIt()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        apple.Apple.RevokeFails = true;
        await DeletionRequestTests.RequestAsync(browser);
        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);
        Assert.Single(apple.Apple.RevokeRequests);
        Assert.Single(Tokens(apple).PendingRevokes());

        await RunWorkerAsync(apple);
        Assert.Single(apple.Apple.RevokeRequests);
        apple.Host.Clock.Advance(AppleDeletionHook.FirstPause);
        await RunWorkerAsync(apple);
        Assert.Equal(2, apple.Apple.RevokeRequests.Count);
        apple.Host.Clock.Advance(AppleDeletionHook.FirstPause);
        await RunWorkerAsync(apple);
        Assert.Equal(2, apple.Apple.RevokeRequests.Count);

        apple.Apple.RevokeFails = false;
        apple.Host.Clock.Advance(AppleDeletionHook.FirstPause);
        await RunWorkerAsync(apple);
        Assert.Equal(3, apple.Apple.RevokeRequests.Count);
        Assert.Empty(Tokens(apple).PendingRevokes());
        Assert.Null(Tokens(apple).Open(userId));
    }

    [PostgresFact]
    public async Task RefusedForSevenDays_IsForgotten()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        apple.Apple.RevokeFails = true;
        await DeletionRequestTests.RequestAsync(browser);
        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);

        for (var hour = 0; hour < 7 * 24; hour += 12)
        {
            apple.Host.Clock.Advance(AppleDeletionHook.MaxPause);
            await RunWorkerAsync(apple);
        }

        apple.Host.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunWorkerAsync(apple);
        Assert.Empty(Tokens(apple).PendingRevokes());
        Assert.Null(Tokens(apple).Open(userId));
        var sent = apple.Apple.RevokeRequests.Count;
        apple.Host.Clock.Advance(AppleDeletionHook.MaxPause);
        await RunWorkerAsync(apple);
        Assert.Equal(sent, apple.Apple.RevokeRequests.Count);
    }

    [PostgresFact]
    public async Task DeletionFoundCommittedLater_StillLeavesTheRevocationPending()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        await DeletionRequestTests.RequestAsync(browser);
        apple.Host.Clock.Advance(AccountDeletion.Delay);

        // An attempt marks the anchor and commits, but nothing after the commit runs (its reply was lost).
        apple.Host.Factory.Services.GetRequiredService<ManifestAnchors>().BeginDelete(userId, apple.Host.Clock.GetUtcNow());
        await using (var context = apple.Host.Contexts.For(userId))
        {
            await context.Database.ExecuteSqlAsync($"DELETE FROM users WHERE id = {userId}");
        }

        apple.Apple.RevokeFails = true;
        await RunWorkerAsync(apple);

        Assert.True(apple.Host.Factory.Services.GetRequiredService<ManifestAnchors>().IsDeleted(userId));
        Assert.Single(Tokens(apple).PendingRevokes());
        apple.Apple.RevokeFails = false;
        apple.Host.Clock.Advance(AppleDeletionHook.FirstPause);
        await RunWorkerAsync(apple);
        Assert.Empty(Tokens(apple).PendingRevokes());
    }

    [PostgresFact]
    public async Task EventsWithoutAnEventTime_AreDedupedOnTheirPayloadOnly()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, passphrase) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        string subject;
        await using (var context = apple.Host.Contexts.For(userId))
        {
            subject = (await context.AppleAccounts.SingleAsync()).Subject;
        }

        var first = Payload(apple, subject);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(apple, first)).StatusCode);
        await AccountSetupFlows.UnlockAsync(apple.Host, userId, browser, passphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/deletion")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(apple, first)).StatusCode);
        await using (var context = apple.Host.Contexts.For(userId))
        {
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionRequestedByApple));
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(apple, Payload(apple, subject))).StatusCode);
        await using (var context = apple.Host.Contexts.For(userId))
        {
            Assert.Equal(2, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionRequestedByApple));
        }
    }

    [PostgresFact]
    public async Task UnreadableAppleKey_DoesNotStopAnyDeletion_AndKeepsTheRevocationsPending()
    {
        await using var apple = AppleHost.Start();
        var (first, firstBrowser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        var (second, secondBrowser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, firstBrowser);
        await LinkAsync(apple, secondBrowser);
        await DeletionRequestTests.RequestAsync(firstBrowser);
        await DeletionRequestTests.RequestAsync(secondBrowser);

        Assert.NotNull(Tokens(apple).Open(first));
        Assert.NotNull(Tokens(apple).Open(second));

        // The key is removed from the instance (here: replaced by something that is no key); the cached secret expires.
        apple.Host.Factory.Services.GetRequiredService<IOptions<AppleSecrets>>().Value.PrivateKey = "no key";
        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);
        Assert.Equal(2, Tokens(apple).PendingRevokes().Count);
        apple.Host.Clock.Advance(AppleDeletionHook.FirstPause);
        await RunWorkerAsync(apple);

        Assert.Equal(0, await DeletionWorkerTests.RowsAsync(apple.Host, first));
        Assert.Equal(0, await DeletionWorkerTests.RowsAsync(apple.Host, second));
        Assert.Equal(2, Tokens(apple).PendingRevokes().Count);
        Assert.Empty(apple.Apple.RevokeRequests);
    }

    [PostgresFact]
    public async Task CancelAfterTheRevocation_KeepsTheAccount_AndAsksToLinkAppleAgain()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        await DeletionRequestTests.RequestAsync(browser);
        apple.Apple.OnRevoke = async () =>
        {
            await using var scope = apple.Host.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AccountDeletion>().CancelAsync(userId, CancellationToken.None);
        };

        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);

        Assert.Single(apple.Apple.RevokeRequests);
        Assert.NotEqual(0, await DeletionWorkerTests.RowsAsync(apple.Host, userId));
        await using var context = apple.Host.Contexts.For(userId);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.AppleRelinkNeeded));
    }

    [PostgresFact]
    public async Task DeletionNoLongerDue_IsNotRevoked()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        var hook = apple.Host.Factory.Services.GetServices<IAccountDeletionHook>().OfType<AppleDeletionHook>().Single();

        Assert.Null(await hook.BeforeDeleteAsync(userId, () => false, CancellationToken.None));
        Assert.Empty(apple.Apple.RevokeRequests);
        Assert.NotNull(Tokens(apple).Open(userId));
    }

    private static async Task LinkAsync(AppleHost apple, Browser browser)
    {
        await AppleHost.UseAntiforgeryAsync(browser);
        var (state, nonce) = await AppleHost.StartAsync(browser, "/auth/apple/link/start");
        using var callback = await AppleHost.CallbackAsync(browser, state, apple.Code(AppleHost.NewSubject(), nonce));
        Assert.Equal("linked", AppleHost.Outcome(callback));
    }

    // An account-delete event without event_time; each call is a new payload (its own jti).
    private static string Payload(AppleHost apple, string subject) => apple.Apple.Sign(new Dictionary<string, object>
    {
        ["iss"] = AppleUrls.Issuer, ["aud"] = FakeApple.ServicesId, ["iat"] = apple.Host.Clock.Now.ToUnixTimeSeconds(),
        ["jti"] = Guid.NewGuid().ToString("N"), ["events"] = JsonSerializer.Serialize(new { type = "account-delete", sub = subject }),
    });

    private static async Task<HttpResponseMessage> PostAsync(AppleHost apple, string payload)
    {
        using var server = apple.Host.NewBrowser();
        server.Origin = null;
        return await server.PostAsync(AppleUrls.NotificationsPath, new { payload });
    }

    private static AppleRefreshTokens Tokens(AppleHost apple) => apple.Host.Factory.Services.GetRequiredService<AppleRefreshTokens>();

    private static Task RunWorkerAsync(AppleHost apple) => DeletionWorkerTests.RunWorkerAsync(apple.Host);
}
