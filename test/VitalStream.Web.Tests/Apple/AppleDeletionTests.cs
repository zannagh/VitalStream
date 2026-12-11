// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Apple;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Accounts;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>
/// The Apple side of account deletion: the grant is revoked at Apple when the account is deleted, and Apple's
/// notifications unlink (consent revoked) or ask for the deletion with its grace (Apple account deleted), each once,
/// only when fresh, and never delete anything at once.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class AppleDeletionTests
{
    [PostgresFact]
    public async Task WebLink_KeepsTheRefreshTokenSealed_AndTheDeletionRevokesIt()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        var code = await LinkAsync(apple, browser);
        var refreshToken = FakeApple.RefreshTokenFor(code);
        var file = Path.Combine(Path.GetDirectoryName(apple.Host.AnchorFile)!, AppleRefreshTokens.FileName);
        Assert.DoesNotContain(refreshToken, await File.ReadAllTextAsync(file), StringComparison.Ordinal);
        Assert.Equal(refreshToken, Tokens(apple).Open(userId));

        await DeletionRequestTests.RequestAsync(browser);
        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);

        var revoke = Assert.Single(apple.Apple.RevokeRequests);
        Assert.Equal(refreshToken, revoke["token"]);
        Assert.Equal("refresh_token", revoke["token_type_hint"]);
        Assert.Equal(FakeApple.ServicesId, revoke["client_id"]);
        Assert.Null(Tokens(apple).Open(userId));
        await using var context = apple.Host.Contexts.For(null);
        Assert.False(await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == userId));
    }

    [PostgresFact]
    public async Task FailedRevocation_DoesNotHoldTheDeletionUp()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        apple.Apple.RevokeFails = true;

        await DeletionRequestTests.RequestAsync(browser);
        apple.Host.Clock.Advance(AccountDeletion.Delay);
        await RunWorkerAsync(apple);

        Assert.Single(apple.Apple.RevokeRequests);
        await using var context = apple.Host.Contexts.For(null);
        Assert.False(await context.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == userId));
    }

    [PostgresFact]
    public async Task RefreshTokenEntry_MovedToAnotherAccount_DoesNotOpen()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        var otherId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var file = Path.Combine(Path.GetDirectoryName(apple.Host.AnchorFile)!, AppleRefreshTokens.FileName);
        var text = await File.ReadAllTextAsync(file);

        // The entry is spliced to another account in the file; a fresh reader (as after a restart) reads it.
        await File.WriteAllTextAsync(file, text.Replace(userId.ToString(), otherId.ToString(), StringComparison.OrdinalIgnoreCase));
        var reread = new AppleRefreshTokens(
            Microsoft.Extensions.Options.Options.Create(new Authentication.Keys.InstanceKeyOptions { AnchorFile = apple.Host.AnchorFile }),
            apple.Host.Factory.Services.GetRequiredService<Authentication.Keys.InstanceKeys>(),
            TimeProvider.System);
        Assert.Null(reread.Open(otherId));
    }

    [PostgresFact]
    public async Task ConsentRevoked_UnlinksAndSignsOut_DeletesNothing()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        var subject = await SubjectAsync(apple, userId);

        using var answer = await NotifyAsync(apple, "consent-revoked", subject);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/auth/me")).StatusCode);
        Assert.Null(Tokens(apple).Open(userId));
        await using var context = apple.Host.Contexts.For(userId);
        Assert.False(await context.AppleAccounts.AnyAsync());
        Assert.False(await context.Sessions.AnyAsync());
        Assert.Null((await context.Users.SingleAsync()).DeleteDueAt);
        Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.AppleConsentRevoked));
        Assert.Empty(apple.Apple.RevokeRequests);
        Assert.DoesNotContain(subject, apple.Host.Logs.Text, StringComparison.Ordinal);
    }

    [PostgresFact]
    public async Task AccountDelete_AsksForTheDeletionWithItsGrace_OnceOnly()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, passphrase) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        var subject = await SubjectAsync(apple, userId);
        var payload = Payload(apple, "account-delete", subject, eventTime: 42);

        using var first = await PostAsync(apple, payload);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await using (var context = apple.Host.Contexts.For(userId))
        {
            var user = await context.Users.SingleAsync();
            Assert.Equal(apple.Host.Clock.Now.ToUnixTimeMilliseconds() + (long)AccountDeletion.Delay.TotalMilliseconds, user.DeleteDueAt!.Value.ToUnixTimeMilliseconds());
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionRequestedByApple));
        }

        // Never at once: the worker leaves it until the grace has run, and the owner can cancel it.
        await RunWorkerAsync(apple);
        await AccountSetupFlows.UnlockAsync(apple.Host, userId, browser, passphrase);
        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync("/account/deletion")).StatusCode);

        // The same notification again, or the same event signed anew, does not ask again.
        using var replay = await PostAsync(apple, payload);
        using var resigned = await PostAsync(apple, Payload(apple, "account-delete", subject, eventTime: 42));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.OK, resigned.StatusCode);
        await using (var context = apple.Host.Contexts.For(userId))
        {
            Assert.Null((await context.Users.SingleAsync()).DeleteDueAt);
            Assert.Equal(1, await context.Notices.CountAsync(n => n.Kind == NoticeKind.DeletionRequestedByApple));
        }
    }

    [PostgresFact]
    public async Task StaleNotification_IsRefused_AndUnknownSubjectsChangeNothing()
    {
        await using var apple = AppleHost.Start();
        var (userId, browser, _) = await CredentialFlows.UnlockedAccountAsync(apple.Host);
        await LinkAsync(apple, browser);
        var subject = await SubjectAsync(apple, userId);
        var stale = Payload(apple, "account-delete", subject, eventTime: 1, issuedAt: apple.Host.Clock.Now - AppleNotifications.MaxAge - TimeSpan.FromSeconds(1));

        using var refused = await PostAsync(apple, stale);
        using var unknown = await NotifyAsync(apple, "account-delete", AppleHost.NewSubject());

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        await using var context = apple.Host.Contexts.For(userId);
        Assert.Null((await context.Users.SingleAsync()).DeleteDueAt);
    }

    [PostgresFact]
    public async Task PlantedLink_IsNotActedOn()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject, tagged: false);

        using var answer = await NotifyAsync(apple, "account-delete", subject);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        await using var context = apple.Host.Contexts.For(userId);
        Assert.Null((await context.Users.SingleAsync()).DeleteDueAt);
    }

    private static async Task<string> LinkAsync(AppleHost apple, Browser browser)
    {
        await AppleHost.UseAntiforgeryAsync(browser);
        var (state, nonce) = await AppleHost.StartAsync(browser, "/auth/apple/link/start");
        var code = apple.Code(AppleHost.NewSubject(), nonce);
        using var callback = await AppleHost.CallbackAsync(browser, state, code);
        Assert.Equal("linked", AppleHost.Outcome(callback));
        return code;
    }

    private static async Task<string> SubjectAsync(AppleHost apple, Guid userId)
    {
        await using var context = apple.Host.Contexts.For(userId);
        return (await context.AppleAccounts.SingleAsync()).Subject;
    }

    private static string Payload(AppleHost apple, string type, string subject, long eventTime, DateTimeOffset? issuedAt = null)
    {
        var events = JsonSerializer.Serialize(new { type, sub = subject, event_time = eventTime });
        return apple.Apple.Sign(new Dictionary<string, object>
        {
            ["iss"] = AppleUrls.Issuer, ["aud"] = FakeApple.ServicesId, ["iat"] = (issuedAt ?? apple.Host.Clock.Now).ToUnixTimeSeconds(),
            ["jti"] = Guid.NewGuid().ToString("N"), ["events"] = events,
        });
    }

    private static Task<HttpResponseMessage> NotifyAsync(AppleHost apple, string type, string subject) =>
        PostAsync(apple, Payload(apple, type, subject, eventTime: apple.Host.Clock.Now.ToUnixTimeMilliseconds()));

    private static async Task<HttpResponseMessage> PostAsync(AppleHost apple, string payload)
    {
        using var server = apple.Host.NewBrowser();
        server.Origin = null;
        return await server.PostAsync(AppleUrls.NotificationsPath, new { payload });
    }

    private static AppleRefreshTokens Tokens(AppleHost apple) => apple.Host.Factory.Services.GetRequiredService<AppleRefreshTokens>();

    private static Task RunWorkerAsync(AppleHost apple) =>
        apple.Host.Factory.Services.GetServices<IHostedService>().OfType<DeletionWorker>().Single().RunOnceAsync(CancellationToken.None);
}
