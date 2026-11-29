// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Text.Json;
using VitalStream.Authentication.Apple;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Apple;

/// <summary>The app's native sign-in (audience = bundle id) and Apple's server-to-server notifications. Synthetic data only.</summary>
[Trait("Db", "Postgres")]
public sealed class AppleAppAndNotificationTests
{
    [PostgresFact]
    public async Task App_SignsInWithBundleAudienceAndANonceUsedOnce()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        using var app = apple.Host.NewBrowser();

        var (nonce, handle) = await NonceAsync(app);
        var token = apple.Apple.IdToken(subject, FakeApple.BundleId, nonce, apple.Host.Clock.Now);
        using var signIn = await app.PostAsync("/auth/apple/app", new { identityToken = token, handle });
        using var replay = await app.PostAsync("/auth/apple/app", new { identityToken = token, handle });

        Assert.Equal(HttpStatusCode.NoContent, signIn.StatusCode);
        Assert.NotNull(app.Session);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [PostgresFact]
    public async Task App_RefusesWebAudienceWrongNonceAndUnlinkedSubject()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        using var app = apple.Host.NewBrowser();
        var now = apple.Host.Clock.Now;

        var (nonce, handle) = await NonceAsync(app);
        using var webAudience = await app.PostAsync("/auth/apple/app", new { identityToken = apple.Apple.IdToken(subject, FakeApple.ServicesId, nonce, now), handle });
        (_, handle) = await NonceAsync(app);
        using var wrongNonce = await app.PostAsync("/auth/apple/app", new { identityToken = apple.Apple.IdToken(subject, FakeApple.BundleId, "other", now), handle });
        (nonce, handle) = await NonceAsync(app);
        using var unlinked = await app.PostAsync("/auth/apple/app", new { identityToken = apple.Apple.IdToken(AppleHost.NewSubject(), FakeApple.BundleId, nonce, now), handle });

        Assert.Equal(HttpStatusCode.BadRequest, webAudience.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongNonce.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, unlinked.StatusCode);
        Assert.Null(app.Session);
    }

    [PostgresFact]
    public async Task App_ATokenWithABadSignatureDoesNotUseUpTheNonce()
    {
        await using var apple = AppleHost.Start();
        var userId = await IdentityFlows.SeedAccountAsync(apple.Host.Contexts);
        var subject = AppleHost.NewSubject();
        await apple.LinkDirectlyAsync(userId, subject);
        using var app = apple.Host.NewBrowser();
        var (nonce, handle) = await NonceAsync(app);
        var now = apple.Host.Clock.Now;
        var token = apple.Apple.IdToken(subject, FakeApple.BundleId, nonce, now);
        var parts = token.Split('.');

        // The same header and claims, signed with a key that is not Apple's.
        var badSignature = apple.Apple.Sign(new { }, key: apple.Apple.StrangerKey).Split('.')[2];

        using var forged = await app.PostAsync("/auth/apple/app", new { identityToken = $"{parts[0]}.{parts[1]}.{badSignature}", handle });
        using var signIn = await app.PostAsync("/auth/apple/app", new { identityToken = token, handle });

        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, signIn.StatusCode);
    }

    [PostgresFact]
    public async Task Notification_VerifiedOnesLogOnlyTheirType()
    {
        await using var apple = AppleHost.Start();
        using var server = apple.Host.NewBrowser();
        server.Origin = null;
        var subject = AppleHost.NewSubject();
        var events = JsonSerializer.Serialize(new { type = "consent-revoked", sub = subject, event_time = 1 });
        var claims = new Dictionary<string, object>
        {
            ["iss"] = AppleUrls.Issuer, ["aud"] = FakeApple.BundleId, ["iat"] = apple.Host.Clock.Now.ToUnixTimeSeconds(),
            ["jti"] = "synthetic-jti", ["events"] = events,
        };

        using var verified = await server.PostAsync(AppleUrls.NotificationsPath, new { payload = apple.Apple.Sign(claims) });
        using var forged = await server.PostAsync(AppleUrls.NotificationsPath, new { payload = apple.Apple.Sign(claims, key: apple.Apple.StrangerKey) });
        using var oversized = await server.PostAsync(AppleUrls.NotificationsPath, new { payload = new string('a', 20_000) });
        claims["aud"] = "another.app";
        using var otherAudience = await server.PostAsync(AppleUrls.NotificationsPath, new { payload = apple.Apple.Sign(claims) });

        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, otherAudience.StatusCode);
        Assert.True(oversized.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge);
        Assert.Contains("consent-revoked", apple.Host.Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(subject, apple.Host.Logs.Text, StringComparison.Ordinal);
    }

    private static async Task<(string Nonce, string Handle)> NonceAsync(Browser app)
    {
        var issued = await app.PostForJsonAsync("/auth/apple/app/nonce");
        return (issued.GetProperty("nonce").GetString()!, issued.GetProperty("handle").GetString()!);
    }
}
